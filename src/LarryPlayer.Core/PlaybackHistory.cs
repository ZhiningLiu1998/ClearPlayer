using System.Text.Json;

namespace LarryPlayer.Core;

/// <summary>Stores the latest 200 resume positions in a local JSON file.</summary>
public sealed class PlaybackHistory
{
    private const int EntryLimit = 200;
    private readonly object _gate = new();
    private readonly string _storagePath;
    private readonly string? _legacyStoragePath;
    private Dictionary<string, HistoryEntry> _entries;

    public PlaybackHistory(string? storagePath = null)
        : this(
            storagePath ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "LarryPlayer", "history.json"),
            storagePath is null
                ? Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                    "ClearPlayer", "history.json")
                : null)
    {
    }

    internal PlaybackHistory(string storagePath, string? legacyStoragePath)
    {
        _storagePath = Path.GetFullPath(storagePath);
        _legacyStoragePath = legacyStoragePath is null ? null : Path.GetFullPath(legacyStoragePath);
        _entries = Load();
    }

    public long GetResumePosition(string mediaPath)
    {
        var path = LocalFile.Normalize(mediaPath);
        lock (_gate)
            return _entries.TryGetValue(path, out var entry) ? entry.PositionMs : 0;
    }

    public void Save(string mediaPath, long positionMs, long durationMs)
    {
        var path = LocalFile.Normalize(mediaPath);
        ArgumentOutOfRangeException.ThrowIfNegative(positionMs);
        ArgumentOutOfRangeException.ThrowIfNegative(durationMs);

        lock (_gate)
        {
            var updated = new Dictionary<string, HistoryEntry>(_entries, LocalFile.Comparer);
            updated.Remove(path);
            if (CanResume(positionMs, durationMs))
                updated[path] = new(path, positionMs, durationMs, DateTimeOffset.UtcNow);

            var newest = updated.Values.OrderByDescending(entry => entry.SavedAtUtc).Take(EntryLimit);
            updated = newest.ToDictionary(entry => entry.Path, LocalFile.Comparer);
            Persist(updated.Values);
            _entries = updated;
        }
    }

    public void Remove(string mediaPath)
    {
        var path = LocalFile.Normalize(mediaPath);
        lock (_gate)
        {
            if (!_entries.ContainsKey(path))
                return;
            var updated = new Dictionary<string, HistoryEntry>(_entries, LocalFile.Comparer);
            updated.Remove(path);
            Persist(updated.Values);
            _entries = updated;
        }
    }

    private Dictionary<string, HistoryEntry> Load()
    {
        var result = new Dictionary<string, HistoryEntry>(LocalFile.Comparer);
        try
        {
            var readPath = File.Exists(_storagePath) ? _storagePath : _legacyStoragePath;
            if (readPath is null || !File.Exists(readPath))
                return result;
            var entries = JsonSerializer.Deserialize<HistoryEntry?[]>(File.ReadAllText(readPath));
            if (entries is null)
                return result;

            foreach (var entry in entries.Where(entry => entry is not null)
                         .OrderBy(entry => entry!.SavedAtUtc))
            {
                if (entry!.DurationMs < 0 || !CanResume(entry.PositionMs, entry.DurationMs))
                    continue;
                try
                {
                    var path = LocalFile.Normalize(entry.Path);
                    result[path] = entry with { Path = path };
                }
                catch (ArgumentException)
                {
                    // One invalid record should not prevent resuming other files.
                }
            }
            return result.Values.OrderByDescending(entry => entry.SavedAtUtc).Take(EntryLimit)
                .ToDictionary(entry => entry.Path, LocalFile.Comparer);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException)
        {
            return result;
        }
    }

    private void Persist(IEnumerable<HistoryEntry> entries)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_storagePath)!);
        var temporaryPath = _storagePath + "." + Guid.NewGuid().ToString("N") + ".tmp";
        try
        {
            File.WriteAllText(temporaryPath, JsonSerializer.Serialize(entries));
            File.Move(temporaryPath, _storagePath, overwrite: true);
        }
        finally
        {
            if (File.Exists(temporaryPath))
                File.Delete(temporaryPath);
        }
    }

    private static bool CanResume(long positionMs, long durationMs) =>
        positionMs >= 5_000 && (durationMs == 0 || positionMs < durationMs - 10_000);

    private sealed record HistoryEntry(string Path, long PositionMs, long DurationMs, DateTimeOffset SavedAtUtc);
}
