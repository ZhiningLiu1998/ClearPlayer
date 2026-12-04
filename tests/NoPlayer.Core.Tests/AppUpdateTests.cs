using System.Net;
using System.Text;
using No.AppUpdates;

namespace NoPlayer.Core.Tests;

public sealed class AppUpdateTests
{
    private static AppRelease Release(string version = "1.2.3") =>
        new("NoPlayer", Version.Parse(version), "v" + version, $"NoPlayer-{version}-win-x64.zip",
            3, "sha256:" + new string('a', 64));

    [Fact]
    public async Task CheckingAndPreparingNeverRequestsRestart()
    {
        var checks = 0;
        var package = new Prepared();
        using var service = new AppUpdateService("1.0.0", _ =>
        {
            checks++;
            return Task.FromResult<AppRelease?>(Release());
        }, (_, progress, _) =>
        {
            progress.Report(50);
            return Task.FromResult<IPreparedAppUpdate>(package);
        });
        var restarts = 0;
        service.RestartRequested += (_, _) => restarts++;
        Assert.Equal(0, checks);
        Assert.Empty(service.State.Message);
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.Available, service.State.Phase);
        Assert.True(service.State.CanDownload);
        await service.DownloadAsync();
        Assert.Equal(UpdatePhase.Ready, service.State.Phase);
        Assert.True(service.State.CanInstall);
        Assert.Null(service.State.ProgressPercent);
        Assert.Equal(0, restarts);
        await service.CheckAsync();
        Assert.Equal(1, checks);
        await service.InstallAsync();
        Assert.Equal(1, package.Applies);
        Assert.Equal(1, restarts);
    }

    [Fact]
    public async Task ConcurrentChecksShareTheSameOperationAndCancelCanBeRetried()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        using var service = new AppUpdateService("1.0.0", async token =>
        {
            if (Interlocked.Increment(ref calls) == 1)
            {
                entered.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return Release();
        }, (_, _, _) => Task.FromResult<IPreparedAppUpdate>(new Prepared()));
        var first = service.CheckAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Same(first, service.CheckAsync());
        service.Cancel();
        await first;
        Assert.Equal(UpdatePhase.Idle, service.State.Phase);
        Assert.True(service.State.CanCheck);
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.Available, service.State.Phase);
        Assert.Equal(2, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task PreparationFailureKeepsDownloadRetryAndNeverExits(bool corruptPackage)
    {
        var attempts = 0;
        using var service = new AppUpdateService("1.0.0", _ => Task.FromResult<AppRelease?>(Release()),
            (_, _, _) => ++attempts == 1
                ? Task.FromException<IPreparedAppUpdate>(corruptPackage
                    ? new InvalidDataException("Verification failed.")
                    : new IOException("Verification failed."))
                : Task.FromResult<IPreparedAppUpdate>(new Prepared()));
        await service.CheckAsync();
        await service.DownloadAsync();
        Assert.Equal(UpdatePhase.Failed, service.State.Phase);
        Assert.Equal("Couldn't download the update. Verification failed.", service.State.Message);
        Assert.True(service.State.CanDownload);
        Assert.False(service.State.CanInstall);
        await service.DownloadAsync();
        Assert.Equal(UpdatePhase.Ready, service.State.Phase);
    }

    [Fact]
    public async Task CancelingARecheckKeepsThePreviouslyCurrentState()
    {
        var entered = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var checks = 0;
        using var service = new AppUpdateService("1.2.3", async token =>
        {
            if (++checks > 1)
            {
                entered.SetResult();
                await Task.Delay(Timeout.Infinite, token);
            }
            return Release();
        }, (_, _, _) => throw new InvalidOperationException("Nothing to download."));
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.Current, service.State.Phase);
        var check = service.CheckAsync();
        await entered.Task.WaitAsync(TimeSpan.FromSeconds(5));
        service.Cancel();
        await check;
        Assert.Equal(UpdatePhase.Current, service.State.Phase);
        Assert.True(service.State.CanCheck);
        Assert.False(service.State.CanDownload);
    }

    [Fact]
    public async Task DevelopmentVersionsDoNotOfferAnOperationThatCannotComplete()
    {
        var calls = 0;
        using var service = new AppUpdateService("0.2.0-dev", _ =>
        {
            calls++;
            return Task.FromResult<AppRelease?>(Release());
        }, (_, _, _) => throw new InvalidOperationException("Not a release."));
        Assert.Equal(UpdatePhase.Idle, service.State.Phase);
        Assert.False(service.State.CanCheck);
        Assert.Contains("development", service.State.Message, StringComparison.OrdinalIgnoreCase);
        await service.CheckAsync();
        Assert.Equal(0, calls);
    }

    [Fact]
    public async Task DefaultFactoryDoesNotOfferUpdatesToATestOrDevelopmentHost()
    {
        using var service = AppUpdateService.CreateDefault("NoPlayer");
        Assert.Equal(UpdatePhase.Idle, service.State.Phase);
        Assert.False(service.State.CanCheck);
        Assert.False(string.IsNullOrWhiteSpace(service.State.Message));
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.Idle, service.State.Phase);
    }

    [Fact]
    public async Task FailedCheckExplainsTheStageAndCanBeRetried()
    {
        var attempts = 0;
        using var service = new AppUpdateService("1.0.0", _ => ++attempts == 1
            ? Task.FromException<AppRelease?>(new HttpRequestException("The connection was interrupted."))
            : Task.FromResult<AppRelease?>(Release()), (_, _, _) =>
                throw new InvalidOperationException("Not downloading in this test."));
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.Failed, service.State.Phase);
        Assert.Equal("Couldn't check for updates. The connection was interrupted.", service.State.Message);
        Assert.True(service.State.CanCheck);
        await service.CheckAsync();
        Assert.Equal(UpdatePhase.Available, service.State.Phase);
    }

    [Fact]
    public async Task BusyAppAndFailedHelperKeepThePreparedPackageForRetry()
    {
        var busy = true;
        var package = new Prepared { Failure = new IOException("Helper failed.") };
        using var service = new AppUpdateService("1.0.0", _ => Task.FromResult<AppRelease?>(Release()),
            (_, _, _) => Task.FromResult<IPreparedAppUpdate>(package), () => !busy);
        var restarts = 0;
        service.RestartRequested += (_, _) => restarts++;
        await service.CheckAsync();
        await service.DownloadAsync();
        await service.InstallAsync();
        Assert.Equal(0, package.Applies);
        Assert.Equal(0, restarts);
        Assert.True(service.State.CanInstall);
        busy = false;
        await service.InstallAsync();
        Assert.Equal(UpdatePhase.Failed, service.State.Phase);
        Assert.True(service.State.CanInstall);
        Assert.Equal(0, restarts);
        package.Failure = null;
        await service.InstallAsync();
        Assert.Equal(1, restarts);
    }

    [Theory]
    [InlineData("1.2.3")]
    [InlineData("1.3.0")]
    public async Task DoesNotOfferAnOlderOrCurrentRelease(string current)
    {
        using var service = new AppUpdateService(current, _ => Task.FromResult<AppRelease?>(Release()),
            (_, _, _) => throw new InvalidOperationException("Must not prepare an older release."));
        await service.CheckAsync();
        await service.DownloadAsync();
        Assert.Equal(UpdatePhase.Current, service.State.Phase);
        Assert.False(service.State.CanDownload);
    }

    [Fact]
    public void CatalogSelectsTheNewestStableMatchingPackage()
    {
        var json = "[" + Entry("v1.2.3") + "," + Entry("v1.10.0") + "," +
            Entry("v2.0.0", draft: true) + "," + Entry("v3.0.0", prerelease: true) + "]";
        var release = GitHubUpdateSource.ParseReleases(Encoding.UTF8.GetBytes(json), "NoPlayer");
        Assert.Equal(new Version(1, 10, 0), release!.Version);
        Assert.Equal("NoPlayer-1.10.0-win-x64.zip", release.AssetName);
        Assert.Equal("github.com", release.DownloadUri.Host);
    }

    [Theory]
    [InlineData("1.0")]
    [InlineData("01.0.0")]
    [InlineData("1.0.0-preview.1")]
    [InlineData("v1.0.0/../../")]
    public void RejectsUnsupportedVersionSyntax(string version) =>
        Assert.Null(GitHubUpdateSource.ParseVersion(version));

    [Theory]
    [InlineData("null")]
    [InlineData("{}")]
    [InlineData("[")]
    public void InvalidCatalogFailsInsteadOfReportingUpToDate(string json) =>
        Assert.Throws<InvalidDataException>(() =>
            GitHubUpdateSource.ParseReleases(Encoding.UTF8.GetBytes(json), "NoPlayer"));

    [Fact]
    public void MissingDigestOnTheLatestPackageDoesNotSilentlyOfferAnOlderRelease()
    {
        var json = "[" + Entry("v1.2.3") + "," + Entry("v1.3.0", digest: "") + "]";
        Assert.Throws<InvalidDataException>(() =>
            GitHubUpdateSource.ParseReleases(Encoding.UTF8.GetBytes(json), "NoPlayer"));
    }

    [Fact]
    public async Task UnsafeRedirectIsNeverRequested()
    {
        var handler = new Handler(_ => new(HttpStatusCode.Redirect)
        {
            Headers = { Location = new Uri("http://untrusted.invalid/package.zip") }
        });
        using var source = new GitHubUpdateSource("NoPlayer", handler);
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<IOException>(() => source.DownloadAsync(Release(), output,
            new Immediate<int?>(_ => { }), CancellationToken.None));
        Assert.Single(handler.Requests);
        Assert.Equal("https", handler.Requests[0].Scheme);
    }

    [Theory]
    [InlineData("ab")]
    [InlineData("abcd")]
    public async Task DownloadRejectsTruncatedAndOversizedResponses(string text)
    {
        using var source = new GitHubUpdateSource("NoPlayer", new Handler(_ =>
            new(HttpStatusCode.OK) { Content = new StringContent(text) }));
        using var output = new MemoryStream();
        await Assert.ThrowsAsync<IOException>(() => source.DownloadAsync(Release(), output,
            new Immediate<int?>(_ => { }), CancellationToken.None));
    }

    private static string Entry(string tag, bool draft = false, bool prerelease = false, string? digest = null) =>
        System.Text.Json.JsonSerializer.Serialize(new
        {
            tag_name = tag, draft, prerelease,
            assets = new[]
            {
                new { name = $"NoPlayer-{tag.TrimStart('v')}-win-x64.zip", state = "uploaded",
                    size = 3, digest = digest ?? "sha256:" + new string('a', 64) }
            }
        });

    private sealed class Prepared : IPreparedAppUpdate
    {
        public int Applies { get; private set; }
        public Exception? Failure { get; set; }
        public Task ApplyAsync(CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            Applies++;
            return Failure is null ? Task.CompletedTask : Task.FromException(Failure);
        }
        public void Dispose() { }
    }

    private sealed class Handler(Func<HttpRequestMessage, HttpResponseMessage> send) : HttpMessageHandler
    {
        public List<Uri> Requests { get; } = [];
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token)
        {
            Requests.Add(request.RequestUri!);
            return Task.FromResult(send(request));
        }
    }

    private sealed class Immediate<T>(Action<T> report) : IProgress<T>
    {
        public void Report(T value) => report(value);
    }
}
