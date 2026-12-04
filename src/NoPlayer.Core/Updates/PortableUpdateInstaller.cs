using System.Diagnostics;
using System.IO.Compression;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace No.AppUpdates;

public sealed record UpdatePackageFile(string Path, long Bytes, string Sha256);
public sealed record UpdatePackageManifest(int Schema, string Application, string Version, string Runtime,
    IReadOnlyList<UpdatePackageFile> Files);

public sealed class PortableUpdateInstaller
{
    public const string ManifestName = "no-update.json";
    private const long MaxUnpackedBytes = 3L * 1024 * 1024 * 1024;
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);
    private readonly string application, target, data;
    private readonly GitHubUpdateSource source;
    private readonly Func<bool> canRestart;

    public PortableUpdateInstaller(string application, string target, string data, GitHubUpdateSource source,
        Func<bool>? canRestart = null)
    {
        GitHubUpdateSource.ValidateApplication(application);
        this.application = application;
        this.target = Path.TrimEndingDirectorySeparator(Path.GetFullPath(target));
        this.data = Path.GetFullPath(data);
        this.source = source;
        this.canRestart = canRestart ?? (() => true);
    }

    public async Task<IPreparedAppUpdate> PrepareAsync(AppRelease release, IProgress<int?> progress, CancellationToken token)
    {
        GitHubUpdateSource.ValidateRelease(release);
        if (release.Application != application)
            throw new InvalidDataException("The update is for another app.");
        EnsureWritableTarget(target);
        var stage = Path.Combine(data, "updates", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(stage);
        try
        {
            RequireSpace(stage, release.Bytes + 64L * 1024 * 1024);
            var archive = Path.Combine(stage, "download.zip");
            await using (var output = new FileStream(archive, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                81920, FileOptions.Asynchronous))
                await source.DownloadAsync(release, output, progress, token).ConfigureAwait(false);
            progress.Report(null);
            var package = Path.Combine(stage, "package");
            var manifest = await VerifyAndExtractAsync(archive, package, release, token).ConfigureAwait(false);
            RequireSpace(target, manifest.Files.Sum(file => file.Bytes) + 64L * 1024 * 1024);
            File.Delete(archive);
            return new Prepared(stage, target, data, release, canRestart);
        }
        catch
        {
            RemoveStage(stage);
            throw;
        }
    }

    public static async Task<UpdatePackageManifest> VerifyAndExtractAsync(
        string archivePath, string destination, AppRelease release, CancellationToken token = default)
    {
        GitHubUpdateSource.ValidateRelease(release);
        using (var input = File.OpenRead(archivePath))
        {
            if (input.Length != release.Bytes ||
                !Convert.ToHexString(await SHA256.HashDataAsync(input, token).ConfigureAwait(false))
                    .Equals(release.Sha256[7..], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update failed SHA-256 verification. The installed app was not changed.");
        }
        if (Directory.Exists(destination) || File.Exists(destination))
            throw new IOException("The update staging destination must be empty.");
        using var zip = ZipFile.OpenRead(archivePath);
        if (zip.Entries.Count > 100_000)
            throw new InvalidDataException("The update contains too many files.");
        var prefix = release.AssetName[..^4] + "/";
        var files = new Dictionary<string, ZipArchiveEntry>(StringComparer.OrdinalIgnoreCase);
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            var name = entry.FullName;
            if (name.StartsWith(prefix, StringComparison.Ordinal))
                name = name[prefix.Length..];
            if (name.Length == 0)
                continue;
            if (((entry.ExternalAttributes >> 16) & 0xF000) == 0xA000 ||
                (entry.ExternalAttributes & (int)FileAttributes.ReparsePoint) != 0)
                throw new InvalidDataException("An update cannot contain symbolic links.");
            ValidateRelativePath(name.TrimEnd('/'));
            if (name.EndsWith('/'))
                continue;
            if (!files.TryAdd(name, entry))
                throw new InvalidDataException("The update has duplicate file names.");
        }
        if (!files.Remove(ManifestName, out var metadata) || metadata.Length > 8 * 1024 * 1024)
            throw new InvalidDataException("The update is missing a supported package manifest.");
        UpdatePackageManifest manifest;
        using (var input = metadata.Open())
        {
            manifest = await JsonSerializer.DeserializeAsync<UpdatePackageManifest>(input, Json, token)
                .ConfigureAwait(false) ?? throw new InvalidDataException("The update manifest is empty.");
        }
        ValidateManifest(manifest, release);
        if (files.Count != manifest.Files.Count)
            throw new InvalidDataException("The update contents do not match its manifest.");
        foreach (var file in manifest.Files)
            if (!files.TryGetValue(file.Path, out var entry) || entry.Length != file.Bytes)
                throw new InvalidDataException($"The update is missing or has changed a file: {file.Path}");
        RequireSpace(Path.GetDirectoryName(Path.GetFullPath(destination))!,
            manifest.Files.Sum(file => file.Bytes) + 64L * 1024 * 1024);
        Directory.CreateDirectory(destination);
        try
        {
            foreach (var file in manifest.Files)
            {
                token.ThrowIfCancellationRequested();
                var path = Path.Combine(destination, file.Path.Replace('/', Path.DirectorySeparatorChar));
                Directory.CreateDirectory(Path.GetDirectoryName(path)!);
                await using var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                    81920, FileOptions.Asynchronous);
                using var input = files[file.Path].Open();
                using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
                var buffer = new byte[81920];
                long written = 0;
                int count;
                while ((count = await input.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
                {
                    written += count;
                    if (written > file.Bytes)
                        throw new InvalidDataException("An update file exceeded its expected size.");
                    hash.AppendData(buffer, 0, count);
                    await output.WriteAsync(buffer.AsMemory(0, count), token).ConfigureAwait(false);
                }
                if (written != file.Bytes || !Convert.ToHexString(hash.GetHashAndReset())
                    .Equals(file.Sha256, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidDataException($"An update file failed verification: {file.Path}");
            }
            await File.WriteAllTextAsync(Path.Combine(destination, ManifestName),
                JsonSerializer.Serialize(manifest, Json), token).ConfigureAwait(false);
            return manifest;
        }
        catch
        {
            Directory.Delete(destination, recursive: true);
            throw;
        }
    }

    public static void ValidateManifest(UpdatePackageManifest manifest, AppRelease release)
    {
        if (manifest.Schema != 1 || manifest.Application != release.Application ||
            manifest.Version != release.Version.ToString(3) || manifest.Runtime != "win-x64" ||
            manifest.Files is null || manifest.Files.Count is 0 or > 100_000)
            throw new InvalidDataException("The update is for another app, version, or platform.");
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        long size = 0;
        foreach (var file in manifest.Files)
        {
            if (file is null)
                throw new InvalidDataException("The update manifest contains an empty file.");
            ValidateRelativePath(file.Path);
            if (file.Path.Equals(ManifestName, StringComparison.OrdinalIgnoreCase) ||
                !names.Add(file.Path) || file.Bytes < 0 || file.Sha256 is null ||
                !Regex.IsMatch(file.Sha256, @"^[0-9a-fA-F]{64}\z"))
                throw new InvalidDataException("The update manifest contains an invalid file.");
            size = checked(size + file.Bytes);
            if (size > MaxUnpackedBytes)
                throw new InvalidDataException("The unpacked update is too large.");
        }
        foreach (var required in new[]
        {
            release.Application + ".exe", release.Application + ".dll",
            release.Application + ".Core.dll", release.Application + ".deps.json",
            release.Application + ".runtimeconfig.json", "coreclr.dll", "hostfxr.dll", "hostpolicy.dll"
        })
            if (!names.Contains(required))
                throw new InvalidDataException($"The update is missing a required runtime file: {required}");
    }

    public static void ValidateRelativePath(string path)
    {
        if (string.IsNullOrWhiteSpace(path) || path.Contains('\\') || path.Length > 32000)
            throw new InvalidDataException("The update contains an unsafe path.");
        foreach (var part in path.Split('/'))
        {
            var stem = part.Split('.')[0];
            if (part is "" or "." or ".." || part.EndsWith(' ') || part.EndsWith('.') ||
                part.Any(c => c < 32 || "<>:\"|?*".Contains(c)) ||
                Regex.IsMatch(stem, @"^(CON|PRN|AUX|NUL|COM[1-9¹²³]|LPT[1-9¹²³]|CONIN\$|CONOUT\$|CLOCK\$)$",
                    RegexOptions.IgnoreCase) || part.StartsWith(".no-update-", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("The update contains an unsafe path.");
        }
    }

    private static void EnsureWritableTarget(string target)
    {
        EnsureNoLinks(target);
        if (!Directory.Exists(target))
            throw new IOException("The installed app folder is missing.");
        var probe = Path.Combine(target, ".no-update-probe-" + Guid.NewGuid().ToString("N"));
        try
        {
            using var stream = new FileStream(probe, FileMode.CreateNew, FileAccess.Write, FileShare.None,
                1, FileOptions.DeleteOnClose);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            throw new IOException("This app folder is not writable. Move the portable app to a writable folder, then retry.", error);
        }
    }

    private static void EnsureNoLinks(string path)
    {
        for (var current = path; !string.IsNullOrEmpty(current); current = Path.GetDirectoryName(current))
        {
            if ((File.GetAttributes(current) & FileAttributes.ReparsePoint) != 0)
                throw new IOException("Updating through a symbolic link is not supported.");
        }
    }

    private static void RequireSpace(string path, long bytes)
    {
        if (new DriveInfo(Path.GetPathRoot(Path.GetFullPath(path))!).AvailableFreeSpace < bytes)
            throw new IOException("There is not enough free disk space to prepare the update.");
    }

    private static void RemoveStage(string stage)
    {
        try { if (Directory.Exists(stage)) Directory.Delete(stage, recursive: true); }
        catch (IOException) { }
        catch (UnauthorizedAccessException) { }
    }

    public static (bool Success, string Message)? ReadReceipt(string data)
    {
        var path = Path.Combine(data, "update-result.json");
        if (!File.Exists(path))
            return null;
        try
        {
            if (new FileInfo(path).Length > 16384)
                throw new InvalidDataException();
            using var json = JsonDocument.Parse(File.ReadAllBytes(path));
            var success = json.RootElement.GetProperty("success").GetBoolean();
            var message = json.RootElement.GetProperty("message").GetString();
            if (string.IsNullOrWhiteSpace(message))
                throw new InvalidDataException();
            File.Delete(path);
            return (success, message);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException or
            KeyNotFoundException or InvalidOperationException)
        {
            return (false, "The previous update result could not be read.");
        }
    }

    private sealed class Prepared(string stage, string target, string data, AppRelease release,
        Func<bool> canRestart) : IPreparedAppUpdate
    {
        private bool handedOff;

        public async Task ApplyAsync(CancellationToken token)
        {
            if (!OperatingSystem.IsWindows())
                throw new InvalidOperationException("In-app installation is available in Windows packages.");
            using var parent = Process.GetCurrentProcess();
            if (!string.Equals(Path.GetFullPath(Environment.ProcessPath!),
                Path.Combine(target, release.Application + ".exe"), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Run the packaged application executable to install an update.");
            EnsureWritableTarget(target);
            var helperPath = Path.Combine(stage, "ApplyUpdate.ps1");
            await using (var output = File.Create(helperPath))
            using (var resource = typeof(PortableUpdateInstaller).Assembly.GetManifestResourceStream("No.AppUpdates.ApplyUpdate.ps1") ??
                throw new IOException("The update helper is missing from this build."))
                await resource.CopyToAsync(output, token).ConfigureAwait(false);
            var plan = Path.Combine(stage, "plan.json");
            await File.WriteAllTextAsync(plan, JsonSerializer.Serialize(new
            {
                application = release.Application, target, package = Path.Combine(stage, "package"),
                version = release.Version.ToString(3), parentId = parent.Id,
                parentStartTicks = parent.StartTime.ToUniversalTime().Ticks,
                receipt = Path.Combine(data, "update-result.json")
            }, Json), token).ConfigureAwait(false);
            var ready = Path.Combine(stage, "ready");
            var commit = Path.Combine(stage, "commit");
            File.Delete(ready);
            File.Delete(commit);
            var info = new ProcessStartInfo(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.System),
                @"WindowsPowerShell\v1.0\powershell.exe"))
            {
                UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = stage
            };
            foreach (var argument in new[] { "-NoLogo", "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass",
                "-File", helperPath, "-Plan", plan })
                info.ArgumentList.Add(argument);
            using var helper = Process.Start(info) ?? throw new IOException("The update helper could not start.");
            try
            {
                var started = Stopwatch.StartNew();
                while (!File.Exists(ready))
                {
                    token.ThrowIfCancellationRequested();
                    if (helper.HasExited || started.Elapsed > TimeSpan.FromSeconds(60))
                        throw new IOException("The update helper is not ready. The app is still running; try again.");
                    await Task.Delay(100, token).ConfigureAwait(false);
                }
                token.ThrowIfCancellationRequested();
                if (!canRestart())
                    throw new InvalidOperationException("Finish the current operation before restarting to update.");
                await File.WriteAllTextAsync(commit, "confirmed", token).ConfigureAwait(false);
                handedOff = true;
            }
            finally
            {
                if (!handedOff && !helper.HasExited)
                {
                    helper.Kill(entireProcessTree: true);
                    await helper.WaitForExitAsync(CancellationToken.None).ConfigureAwait(false);
                }
            }
        }

        public void Dispose() { if (!handedOff) RemoveStage(stage); }
    }
}
