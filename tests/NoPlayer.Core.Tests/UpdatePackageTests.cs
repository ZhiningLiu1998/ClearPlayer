using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using No.AppUpdates;

namespace NoPlayer.Core.Tests;

public sealed class UpdatePackageTests
{
    private static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task VerifiesFlatAndWrappedPortablePackages(bool wrapped)
    {
        using var work = new Work();
        var release = MakePackage(work, wrapped: wrapped);
        var target = Path.Combine(work.Path, "package");
        var manifest = await PortableUpdateInstaller.VerifyAndExtractAsync(work.Archive, target, release);
        Assert.Equal("NoPlayer", manifest.Application);
        Assert.True(File.Exists(Path.Combine(target, "NoPlayer.exe")));
        Assert.True(File.Exists(Path.Combine(target, PortableUpdateInstaller.ManifestName)));
        Assert.Equal("payload", await File.ReadAllTextAsync(Path.Combine(target, "plugins", "video.dll")));
    }

    [Fact]
    public async Task DigestFailureDoesNotCreateDestination()
    {
        using var work = new Work();
        var release = MakePackage(work) with { Sha256 = "sha256:" + new string('b', 64) };
        var destination = Path.Combine(work.Path, "package");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PortableUpdateInstaller.VerifyAndExtractAsync(work.Archive, destination, release));
        Assert.False(Directory.Exists(destination));
    }

    [Theory]
    [InlineData("../outside.txt")]
    [InlineData("C:/outside.txt")]
    [InlineData("folder\\outside.txt")]
    [InlineData("CON.txt")]
    [InlineData("folder/trailing.")]
    [InlineData("/absolute")]
    public async Task RejectsUnsafePackagePaths(string name)
    {
        using var work = new Work();
        var release = MakePackage(work, extraName: name);
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PortableUpdateInstaller.VerifyAndExtractAsync(work.Archive, Path.Combine(work.Path, "out"), release));
        Assert.False(Directory.Exists(Path.Combine(work.Path, "out")));
    }

    [Fact]
    public async Task AChangedFileFailsAndRemovesPartialStaging()
    {
        using var work = new Work();
        var release = MakePackage(work, damagedPayload: true);
        var destination = Path.Combine(work.Path, "out");
        await Assert.ThrowsAsync<InvalidDataException>(() =>
            PortableUpdateInstaller.VerifyAndExtractAsync(work.Archive, destination, release));
        Assert.False(Directory.Exists(destination));
    }

    [Theory]
    [InlineData("NoZip", "1.2.3", "win-x64")]
    [InlineData("NoPlayer", "1.2.4", "win-x64")]
    [InlineData("NoPlayer", "1.2.3", "linux-x64")]
    public void RejectsWrongProductVersionAndPlatform(string app, string version, string runtime)
    {
        var release = new AppRelease("NoPlayer", new(1, 2, 3), "v1.2.3", "NoPlayer-1.2.3-win-x64.zip",
            10, "sha256:" + new string('a', 64));
        var manifest = new UpdatePackageManifest(1, app, version, runtime, []);
        Assert.Throws<InvalidDataException>(() => PortableUpdateInstaller.ValidateManifest(manifest, release));
    }

    [Fact]
    public async Task ExistingStagingDirectoryIsNeverRemovedOrOverwritten()
    {
        using var work = new Work();
        var release = MakePackage(work);
        var destination = Path.Combine(work.Path, "existing");
        Directory.CreateDirectory(destination);
        var original = Path.Combine(destination, "keep.txt");
        await File.WriteAllTextAsync(original, "keep");
        await Assert.ThrowsAsync<IOException>(() =>
            PortableUpdateInstaller.VerifyAndExtractAsync(work.Archive, destination, release));
        Assert.Equal("keep", await File.ReadAllTextAsync(original));
    }

    [Fact]
    public void AFailedReceiptIsShownOnceAndInvalidReceiptsAreKept()
    {
        using var work = new Work();
        var path = Path.Combine(work.Path, "update-result.json");
        File.WriteAllText(path, """{"success":false,"message":"An app file was locked. The previous version was restored."}""");
        var result = PortableUpdateInstaller.ReadReceipt(work.Path);
        Assert.False(result!.Value.Success);
        Assert.Contains("restored", result.Value.Message);
        Assert.False(File.Exists(path));
        File.WriteAllText(path, "{invalid");
        Assert.False(PortableUpdateInstaller.ReadReceipt(work.Path)!.Value.Success);
        Assert.Equal("{invalid", File.ReadAllText(path));
    }

    private static AppRelease MakePackage(Work work, bool wrapped = false, string? extraName = null,
        bool damagedPayload = false)
    {
        var data = new Dictionary<string, byte[]>(StringComparer.Ordinal)
        {
            ["NoPlayer.exe"] = "launcher"u8.ToArray(), ["NoPlayer.dll"] = "app"u8.ToArray(),
            ["NoPlayer.Core.dll"] = "core"u8.ToArray(), ["NoPlayer.deps.json"] = "{}"u8.ToArray(),
            ["NoPlayer.runtimeconfig.json"] = "{}"u8.ToArray(), ["coreclr.dll"] = "runtime"u8.ToArray(),
            ["hostfxr.dll"] = "host"u8.ToArray(), ["hostpolicy.dll"] = "policy"u8.ToArray(),
            [extraName ?? "plugins/video.dll"] = "payload"u8.ToArray()
        };
        var manifest = new UpdatePackageManifest(1, "NoPlayer", "1.2.3", "win-x64",
            data.Select(pair => new UpdatePackageFile(pair.Key, pair.Value.Length,
                Convert.ToHexString(SHA256.HashData(pair.Value)))).ToArray());
        var prefix = wrapped ? "NoPlayer-1.2.3-win-x64/" : "";
        using (var archive = ZipFile.Open(work.Archive, ZipArchiveMode.Create))
        {
            foreach (var (name, bytes) in data)
            {
                using var output = archive.CreateEntry(prefix + name).Open();
                output.Write(damagedPayload && name == "plugins/video.dll" ? "changed"u8.ToArray() : bytes);
            }
            using var metadata = archive.CreateEntry(prefix + PortableUpdateInstaller.ManifestName).Open();
            metadata.Write(JsonSerializer.SerializeToUtf8Bytes(manifest, Json));
        }
        var packageBytes = File.ReadAllBytes(work.Archive);
        return new("NoPlayer", new(1, 2, 3), "v1.2.3", "NoPlayer-1.2.3-win-x64.zip", packageBytes.Length,
            "sha256:" + Convert.ToHexString(SHA256.HashData(packageBytes)));
    }

    private sealed class Work : IDisposable
    {
        public string Path { get; } = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "no-update-tests-" + Guid.NewGuid().ToString("N"));
        public string Archive => System.IO.Path.Combine(Path, "update.zip");
        public Work() => Directory.CreateDirectory(Path);
        public void Dispose() => Directory.Delete(Path, recursive: true);
    }
}
