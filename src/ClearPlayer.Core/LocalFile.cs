namespace ClearPlayer.Core;

internal static class LocalFile
{
    internal static StringComparer Comparer { get; } =
        OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    internal static string Normalize(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        if (Uri.TryCreate(path, UriKind.Absolute, out var uri) && !uri.IsFile)
            throw new ArgumentException("Choose a local file, not a network URL.", nameof(path));
        return Path.GetFullPath(path);
    }

    internal static string RequireExisting(string path)
    {
        var fullPath = Normalize(path);
        if (Directory.Exists(fullPath))
            throw new ArgumentException("Choose a file, not a folder.", nameof(path));
        if (!File.Exists(fullPath))
            throw new FileNotFoundException("The selected file could not be found.", fullPath);
        return fullPath;
    }
}
