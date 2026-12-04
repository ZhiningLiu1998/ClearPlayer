using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace No.AppUpdates;

public sealed class GitHubUpdateSource : IDisposable
{
    public const long MaxPackageBytes = 1024L * 1024 * 1024;
    private const int MaxMetadataBytes = 2 * 1024 * 1024;
    private readonly string application;
    private readonly HttpClient client;

    public GitHubUpdateSource(string application, HttpMessageHandler? handler = null)
    {
        ValidateApplication(application);
        this.application = application;
        client = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false })
        {
            Timeout = Timeout.InfiniteTimeSpan
        };
        client.DefaultRequestHeaders.UserAgent.ParseAdd(application + "-Updater");
        client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
        client.DefaultRequestHeaders.Add("X-GitHub-Api-Version", "2022-11-28");
    }

    public static void ValidateApplication(string application)
    {
        if (application is not ("NoPlayer" or "NoZip"))
            throw new ArgumentException("Choose NoPlayer or NoZip.", nameof(application));
    }

    public static Version? ParseVersion(string? text)
    {
        if (text is null || !Regex.IsMatch(text, @"^v?(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\.(0|[1-9][0-9]*)\z"))
            return null;
        return Version.TryParse(text.TrimStart('v'), out var version) ? version : null;
    }

    public async Task<AppRelease?> LatestAsync(CancellationToken token = default)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            using var response = await client.GetAsync(
                $"https://api.github.com/repos/ZhiningLiu1998/{application}/releases?per_page=100",
                HttpCompletionOption.ResponseHeadersRead, timeout.Token).ConfigureAwait(false);
            RequireSuccess(response);
            using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
            using var output = new MemoryStream();
            await CopyLimitedAsync(input, output, MaxMetadataBytes, null, timeout.Token).ConfigureAwait(false);
            return ParseReleases(output.ToArray(), application);
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("Checking for updates timed out. Try again.");
        }
    }

    public static AppRelease? ParseReleases(ReadOnlyMemory<byte> json, string application)
    {
        ValidateApplication(application);
        if (json.Length > MaxMetadataBytes)
            throw new InvalidDataException("The release information is too large.");
        try
        {
            using var document = JsonDocument.Parse(json);
            if (document.RootElement.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("GitHub returned invalid release information.");
            AppRelease? latest = null;
            foreach (var entry in document.RootElement.EnumerateArray())
            {
                if (!entry.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                    !entry.TryGetProperty("prerelease", out var prerelease) || prerelease.ValueKind != JsonValueKind.False ||
                    !entry.TryGetProperty("tag_name", out var tagValue) || tagValue.ValueKind != JsonValueKind.String ||
                    ParseVersion(tagValue.GetString()) is not { } version ||
                    !entry.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                    continue;
                var name = $"{application}-{version.ToString(3)}-win-x64.zip";
                foreach (var asset in assets.EnumerateArray())
                {
                    if (!asset.TryGetProperty("name", out var assetName) || assetName.GetString() != name ||
                        !asset.TryGetProperty("state", out var status) || status.GetString() != "uploaded")
                        continue;
                    if (latest is not null && latest.Version >= version)
                        continue;
                    var bytes = asset.TryGetProperty("size", out var size) && size.TryGetInt64(out var length) ? length : 0;
                    var digest = asset.TryGetProperty("digest", out var hash) && hash.ValueKind == JsonValueKind.String
                        ? hash.GetString() ?? "" : "";
                    latest = new(application, version, tagValue.GetString()!, name, bytes, digest);
                }
            }
            if (latest is not null)
                ValidateRelease(latest);
            return latest;
        }
        catch (Exception error) when (error is JsonException or InvalidOperationException)
        {
            throw new InvalidDataException("GitHub returned invalid release information.", error);
        }
    }

    public static void ValidateRelease(AppRelease release)
    {
        ArgumentNullException.ThrowIfNull(release);
        ValidateApplication(release.Application);
        if (ParseVersion(release.Tag) != release.Version ||
            release.AssetName != $"{release.Application}-{release.Version.ToString(3)}-win-x64.zip")
            throw new InvalidDataException("The update does not match this app or version.");
        if (release.Bytes is <= 0 or > MaxPackageBytes ||
            !Regex.IsMatch(release.Sha256, @"^sha256:[0-9a-fA-F]{64}\z"))
            throw new InvalidDataException("The release is missing valid size or SHA-256 verification data.");
    }

    public async Task DownloadAsync(AppRelease release, Stream destination, IProgress<int?> progress, CancellationToken token)
    {
        ValidateRelease(release);
        if (release.Application != application)
            throw new InvalidDataException("The update is for another app.");
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(token);
        timeout.CancelAfter(TimeSpan.FromMinutes(15));
        var uri = release.DownloadUri;
        try
        {
            for (var redirects = 0; redirects <= 5; redirects++)
            {
                if (uri.Scheme != "https" || uri.UserInfo.Length != 0 || !uri.IsDefaultPort ||
                    uri.Host is not ("github.com" or "release-assets.githubusercontent.com" or "objects.githubusercontent.com"))
                    throw new IOException("The download was redirected to an unsupported location.");
                using var response = await client.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, timeout.Token)
                    .ConfigureAwait(false);
                if (response.StatusCode is HttpStatusCode.MovedPermanently or HttpStatusCode.Redirect or
                    HttpStatusCode.SeeOther or HttpStatusCode.TemporaryRedirect or HttpStatusCode.PermanentRedirect)
                {
                    uri = response.Headers.Location is { } location ? new Uri(uri, location) :
                        throw new IOException("The download redirect is missing its destination.");
                    continue;
                }
                RequireSuccess(response);
                if (response.Content.Headers.ContentLength is { } expected && expected != release.Bytes)
                    throw new IOException("The update size does not match the release.");
                using var input = await response.Content.ReadAsStreamAsync(timeout.Token).ConfigureAwait(false);
                var bytes = await CopyLimitedAsync(input, destination, release.Bytes,
                    count => progress.Report((int)(100.0 * count / release.Bytes)), timeout.Token).ConfigureAwait(false);
                if (bytes != release.Bytes)
                    throw new IOException("The update download is incomplete. Try again.");
                return;
            }
            throw new IOException("The download was redirected too many times.");
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested)
        {
            throw new IOException("Downloading the update timed out. Try again.");
        }
    }

    private static async Task<long> CopyLimitedAsync(Stream source, Stream destination, long limit,
        Action<long>? progress, CancellationToken token)
    {
        var buffer = new byte[81920];
        long total = 0;
        int read;
        while ((read = await source.ReadAsync(buffer, token).ConfigureAwait(false)) != 0)
        {
            total += read;
            if (total > limit)
                throw new IOException("The downloaded data exceeds its expected size.");
            await destination.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
            progress?.Invoke(total);
        }
        return total;
    }

    private static void RequireSuccess(HttpResponseMessage response)
    {
        if (response.StatusCode is HttpStatusCode.Forbidden or HttpStatusCode.TooManyRequests)
            throw new IOException("GitHub is limiting update requests. Try again later.");
        if (!response.IsSuccessStatusCode)
            throw new IOException($"The update server returned HTTP {(int)response.StatusCode}. Try again.");
    }

    public void Dispose() => client.Dispose();
}
