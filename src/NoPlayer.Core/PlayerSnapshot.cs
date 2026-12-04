namespace NoPlayer.Core;

public sealed record MediaTrack(int Id, string Name);
public sealed record MediaChapter(int Id, string Name, long PositionMs, long DurationMs);

public sealed record PlayerSnapshot
{
    public string? Path { get; init; }
    public bool IsPlaying { get; init; }
    public long PositionMs { get; init; }
    public long DurationMs { get; init; }
    public int Volume { get; init; } = 100;
    public bool IsMuted { get; init; }
    public float Rate { get; init; } = 1f;
    public IReadOnlyList<MediaTrack> AudioTracks { get; init; } = Array.Empty<MediaTrack>();
    public IReadOnlyList<MediaTrack> SubtitleTracks { get; init; } = Array.Empty<MediaTrack>();
    public int AudioTrackId { get; init; } = -1;
    public int SubtitleTrackId { get; init; } = -1;
    public long AudioDelayMs { get; init; }
    public long SubtitleDelayMs { get; init; }
    public IReadOnlyList<MediaChapter> Chapters { get; init; } = Array.Empty<MediaChapter>();
    public int ChapterIndex { get; init; } = -1;
}
