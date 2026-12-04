using System.Reflection;
using System.Runtime.InteropServices;

namespace No.AppUpdates;

public enum UpdatePhase { Idle, Checking, Current, Available, Downloading, Ready, Installing, Failed }

public sealed record UpdateSnapshot
{
    public required string CurrentVersion { get; init; }
    public string? LatestVersion { get; init; }
    public string Message { get; init; } = "";
    public UpdatePhase Phase { get; init; }
    public int? ProgressPercent { get; init; }
    public bool CanCheck { get; init; } = true;
    public bool CanDownload { get; init; }
    public bool CanInstall { get; init; }
}

public interface IAppUpdateService : IDisposable
{
    UpdateSnapshot State { get; }
    event EventHandler? StateChanged;
    event EventHandler? RestartRequested;
    Task CheckAsync(CancellationToken token = default);
    Task DownloadAsync(CancellationToken token = default);
    Task InstallAsync(CancellationToken token = default);
    void Cancel();
}

public sealed record AppRelease(string Application, Version Version, string Tag, string AssetName,
    long Bytes, string Sha256)
{
    public Uri DownloadUri => new($"https://github.com/ZhiningLiu1998/{Application}/releases/download/" +
        $"{Uri.EscapeDataString(Tag)}/{Uri.EscapeDataString(AssetName)}");
}

/// <summary>A verified package. Apply returns only after a separate installer is ready for the app to exit.</summary>
public interface IPreparedAppUpdate : IDisposable
{
    Task ApplyAsync(CancellationToken token);
}

/// <summary>Manual updates only. Events can be raised from a worker thread.</summary>
public sealed class AppUpdateService : IAppUpdateService
{
    private readonly object gate = new();
    private readonly Func<CancellationToken, Task<AppRelease?>> check;
    private readonly Func<AppRelease, IProgress<int?>, CancellationToken, Task<IPreparedAppUpdate>> prepare;
    private readonly Func<bool> canRestart;
    private readonly IDisposable? ownedSource;
    private readonly string? unavailableReason;
    private UpdateSnapshot state;
    private AppRelease? release;
    private IPreparedAppUpdate? prepared;
    private CancellationTokenSource? operation;
    private Task inFlight = Task.CompletedTask;
    private bool disposed;

    public AppUpdateService(string currentVersion, Func<CancellationToken, Task<AppRelease?>> check,
        Func<AppRelease, IProgress<int?>, CancellationToken, Task<IPreparedAppUpdate>> prepare,
        Func<bool>? canRestart = null, IDisposable? ownedSource = null, string? unavailableReason = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(currentVersion);
        this.check = check ?? throw new ArgumentNullException(nameof(check));
        this.prepare = prepare ?? throw new ArgumentNullException(nameof(prepare));
        this.canRestart = canRestart ?? (() => true);
        this.ownedSource = ownedSource;
        this.unavailableReason = unavailableReason ?? (GitHubUpdateSource.ParseVersion(currentVersion) is null
            ? "Updates are not available in this development build." : null);
        state = new()
        {
            CurrentVersion = currentVersion,
            CanCheck = this.unavailableReason is null,
            Message = this.unavailableReason ?? ""
        };
    }

    public static AppUpdateService CreateDefault(string appName, Func<bool>? canRestart = null)
    {
        GitHubUpdateSource.ValidateApplication(appName);
        var entry = Assembly.GetEntryAssembly();
        var version = entry?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?
            .InformationalVersion.Split('+')[0] ?? entry?.GetName().Version?.ToString(3) ?? "0.0.0";
        var source = new GitHubUpdateSource(appName);
        var data = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), appName);
        var installer = new PortableUpdateInstaller(appName, AppContext.BaseDirectory, data, source, canRestart);
        var unavailable = !OperatingSystem.IsWindows() || RuntimeInformation.ProcessArchitecture != Architecture.X64
            ? "In-app updates are available in the Windows x64 app."
            : !string.Equals(Environment.ProcessPath, Path.Combine(AppContext.BaseDirectory, appName + ".exe"),
                    StringComparison.OrdinalIgnoreCase) ||
                !File.Exists(Path.Combine(AppContext.BaseDirectory, PortableUpdateInstaller.ManifestName)) ||
                !File.Exists(Path.Combine(AppContext.BaseDirectory, "coreclr.dll"))
                ? "Run the complete portable app package to use in-app updates." : null;
        var service = new AppUpdateService(version, source.LatestAsync, installer.PrepareAsync, canRestart,
            source, unavailable);
        if (!service.State.CanCheck)
            return service;
        var receipt = PortableUpdateInstaller.ReadReceipt(data);
        if (receipt is not null)
            service.state = service.state with
            {
                Message = receipt.Value.Message,
                Phase = receipt.Value.Success ? UpdatePhase.Idle : UpdatePhase.Failed
            };
        return service;
    }

    public UpdateSnapshot State { get { lock (gate) return state; } }
    public event EventHandler? StateChanged;
    public event EventHandler? RestartRequested;

    public Task CheckAsync(CancellationToken token = default) =>
        Run(UpdatePhase.Checking, () => state.CanCheck, "Checking for updates…", async cancellation =>
        {
            var current = GitHubUpdateSource.ParseVersion(state.CurrentVersion) ??
                throw new InvalidOperationException("Use a packaged release to check for updates.");
            var latest = await check(cancellation).ConfigureAwait(false);
            cancellation.ThrowIfCancellationRequested();
            lock (gate)
            {
                release = latest is not null && latest.Version > current ? latest : null;
                SetState(release is null ? UpdatePhase.Current : UpdatePhase.Available,
                    latest is null ? "No Windows release is available yet." :
                    release is null ? "You have the latest version." : $"Version {latest.Version.ToString(3)} is available.");
            }
        }, token);

    public Task DownloadAsync(CancellationToken token = default) =>
        Run(UpdatePhase.Downloading, () => state.CanDownload, "Downloading update…", async cancellation =>
        {
            AppRelease selected;
            lock (gate) selected = release!;
            var result = await prepare(selected, new DownloadProgress(this), cancellation).ConfigureAwait(false);
            try
            {
                cancellation.ThrowIfCancellationRequested();
                lock (gate)
                {
                    ObjectDisposedException.ThrowIf(disposed, this);
                    prepared = result;
                    result = null!;
                    SetState(UpdatePhase.Ready, "The update is ready. Restart when you are finished.");
                }
            }
            finally { result?.Dispose(); }
        }, token);

    public Task InstallAsync(CancellationToken token = default) =>
        Run(UpdatePhase.Installing, () => state.CanInstall, "Preparing to restart…", async cancellation =>
        {
            if (!canRestart())
                throw new InvalidOperationException("Finish the current operation before restarting to update.");
            IPreparedAppUpdate package;
            lock (gate) package = prepared!;
            await package.ApplyAsync(cancellation).ConfigureAwait(false);
            // The helper owns the package now. Closing the app will not discard it.
            RestartRequested?.Invoke(this, EventArgs.Empty);
        }, token);

    private Task Run(UpdatePhase phase, Func<bool> allowed, string message,
        Func<CancellationToken, Task> action, CancellationToken token)
    {
        Task task;
        lock (gate)
        {
            if (disposed)
                return Task.CompletedTask;
            if (!inFlight.IsCompleted)
                return inFlight;
            if (!allowed())
                return Task.CompletedTask;
            operation?.Dispose();
            operation = CancellationTokenSource.CreateLinkedTokenSource(token);
            var cancellation = operation.Token;
            var previous = state;
            SetState(phase, message);
            task = inFlight = Task.Run(async () =>
            {
                try { await action(cancellation).ConfigureAwait(false); }
                catch (OperationCanceledException) when (cancellation.IsCancellationRequested)
                {
                    lock (gate)
                        SetState(prepared is not null ? UpdatePhase.Ready :
                            release is not null ? UpdatePhase.Available :
                            previous.Phase == UpdatePhase.Current ? UpdatePhase.Current : UpdatePhase.Idle,
                            "Update canceled.");
                }
                catch (Exception error)
                {
                    lock (gate)
                        SetState(UpdatePhase.Failed, ErrorMessage(phase, error));
                }
                finally { Notify(); }
            }, CancellationToken.None);
        }
        Notify();
        return task;
    }

    private void SetState(UpdatePhase phase, string message)
    {
        var busy = phase is UpdatePhase.Checking or UpdatePhase.Downloading or UpdatePhase.Installing;
        state = state with
        {
            Phase = phase, Message = message,
            LatestVersion = release?.Version.ToString(3),
            ProgressPercent = null,
            CanCheck = unavailableReason is null && !busy && prepared is null,
            CanDownload = !busy && release is not null && prepared is null,
            CanInstall = !busy && prepared is not null
        };
    }

    private static string ErrorMessage(UpdatePhase phase, Exception error)
    {
        var step = phase switch
        {
            UpdatePhase.Checking => "Couldn't check for updates.",
            UpdatePhase.Downloading => "Couldn't download the update.",
            _ => "Couldn't install the update."
        };
        var detail = error is OperationCanceledException
            ? "The connection timed out. Try again."
            : error is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException or HttpRequestException
                ? error.Message : "Try again.";
        return step + " " + detail;
    }

    public void Cancel() { lock (gate) operation?.Cancel(); }

    public void Dispose()
    {
        lock (gate)
        {
            if (disposed)
                return;
            disposed = true;
            operation?.Cancel();
        }
        _ = inFlight.ContinueWith(_ =>
        {
            prepared?.Dispose();
            operation?.Dispose();
            ownedSource?.Dispose();
        }, CancellationToken.None, TaskContinuationOptions.ExecuteSynchronously, TaskScheduler.Default);
    }

    private void Notify()
    {
        lock (gate) { if (disposed) return; }
        StateChanged?.Invoke(this, EventArgs.Empty);
    }

    private sealed class DownloadProgress(AppUpdateService owner) : IProgress<int?>
    {
        public void Report(int? value)
        {
            lock (owner.gate)
            {
                if (owner.disposed || owner.state.Phase != UpdatePhase.Downloading)
                    return;
                owner.state = owner.state with { ProgressPercent = value is { } number ? Math.Clamp(number, 0, 100) : null };
            }
            owner.Notify();
        }
    }
}
