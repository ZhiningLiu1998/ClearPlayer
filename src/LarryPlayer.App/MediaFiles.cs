namespace LarryPlayer.App;

/// <summary>Sorts user-supplied paths into playable files and subtitles.</summary>
internal static class MediaFiles
{
    private static readonly string[] MediaExtensions =
    [
        ".mp4", ".m4v", ".mkv", ".webm", ".avi", ".mov", ".wmv", ".flv", ".ts", ".m2ts", ".mts",
        ".mpg", ".mpeg", ".vob", ".3gp", ".ogv", ".mp3", ".m4a", ".aac", ".flac", ".wav", ".ogg",
        ".opus", ".wma"
    ];

    private static readonly string[] SubtitleExtensions = [".srt", ".ass", ".ssa", ".vtt", ".sub", ".idx", ".smi"];

    public static IReadOnlyList<string> MediaPatterns { get; } = MediaExtensions.Select(e => "*" + e).ToArray();
    public static IReadOnlyList<string> SubtitlePatterns { get; } = SubtitleExtensions.Select(e => "*" + e).ToArray();

    public static bool IsSubtitle(string path) => HasExtension(path, SubtitleExtensions);

    /// <summary>Resolves files and folders; folders contribute their media files in natural order.</summary>
    public static Selection Resolve(IEnumerable<string> paths)
    {
        var media = new List<string>();
        var subtitles = new List<string>();
        var skipped = new List<string>();
        foreach (var raw in paths)
        {
            string path;
            try
            {
                path = Path.GetFullPath(raw);
            }
            catch (Exception error) when (error is ArgumentException or NotSupportedException or PathTooLongException)
            {
                skipped.Add(raw);
                continue;
            }

            if (Directory.Exists(path))
            {
                var found = FolderMedia(path);
                if (found.Count == 0)
                    skipped.Add(path);
                media.AddRange(found);
            }
            else if (!File.Exists(path))
                skipped.Add(path);
            else if (IsSubtitle(path))
                subtitles.Add(path);
            else
                media.Add(path);
        }
        return new Selection(media, subtitles, skipped);
    }

    public static List<string> SortNaturally(IEnumerable<string> paths)
    {
        var list = paths.ToList();
        list.Sort(NaturalComparer.Instance);
        return list;
    }

    private static List<string> FolderMedia(string folder)
    {
        try
        {
            return SortNaturally(Directory.EnumerateFiles(folder).Where(file => HasExtension(file, MediaExtensions)));
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            return [];
        }
    }

    private static bool HasExtension(string path, string[] extensions) =>
        extensions.Contains(Path.GetExtension(path), StringComparer.OrdinalIgnoreCase);

    internal sealed record Selection(List<string> Media, List<string> Subtitles, List<string> Skipped);

    /// <summary>Orders "Episode 2" before "Episode 10".</summary>
    private sealed class NaturalComparer : IComparer<string>
    {
        public static readonly NaturalComparer Instance = new();

        public int Compare(string? x, string? y)
        {
            if (x is null || y is null)
                return string.Compare(x, y, StringComparison.OrdinalIgnoreCase);
            int i = 0, j = 0;
            while (i < x.Length && j < y.Length)
            {
                if (char.IsAsciiDigit(x[i]) && char.IsAsciiDigit(y[j]))
                {
                    int startX = i, startY = j;
                    while (i < x.Length && char.IsAsciiDigit(x[i])) i++;
                    while (j < y.Length && char.IsAsciiDigit(y[j])) j++;
                    var a = x[startX..i].TrimStart('0');
                    var b = y[startY..j].TrimStart('0');
                    var order = a.Length != b.Length ? a.Length.CompareTo(b.Length) : string.CompareOrdinal(a, b);
                    if (order != 0)
                        return order;
                }
                else
                {
                    var order = char.ToUpperInvariant(x[i]).CompareTo(char.ToUpperInvariant(y[j]));
                    if (order != 0)
                        return order;
                    i++;
                    j++;
                }
            }
            return (x.Length - i).CompareTo(y.Length - j);
        }
    }
}
