using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Nodes;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Media.Imaging;
using Avalonia.Platform;

// Shared by NoPlayer and NoZip; both repositories keep an identical copy (see docs/DESIGN.md).
namespace No.Appearance;

/// <summary>
/// The app's settings: one JSON object in a small file. Of the file and the files of the app's earlier names, the
/// first that exists is the one read, even when it cannot be read; the ones after it are not. A write changes one
/// key of that document and writes it to the file, so other keys stay and the first write carries an earlier file's
/// values over. Earlier files are never written or changed. Read and write problems never reach the app.
/// </summary>
public sealed class AppSettingsFile
{
    private readonly string _path;
    private readonly string[] _legacyPaths;

    /// <param name="legacyPaths">The files of the app's earlier names, newest first.</param>
    public AppSettingsFile(string path, params string[] legacyPaths)
    {
        ArgumentNullException.ThrowIfNull(path);
        ArgumentNullException.ThrowIfNull(legacyPaths);
        _path = Path.GetFullPath(path);
        _legacyPaths = Array.ConvertAll(legacyPaths, Path.GetFullPath);
    }

    /// <summary>
    /// %LOCALAPPDATA%\<paramref name="appName"/>\settings.json, with the same file of each earlier name, newest first.
    /// </summary>
    public static AppSettingsFile ForApp(string appName, params string[] legacyAppNames)
    {
        var data = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
        return new(Path.Combine(data, appName, "settings.json"),
            Array.ConvertAll(legacyAppNames, name => Path.Combine(data, name, "settings.json")));
    }

    /// <summary>The saved true or false, or null when the key is missing or holds anything else.</summary>
    public bool? ReadBoolean(string key) =>
        Read()?[key] is JsonValue value && value.TryGetValue<bool>(out var result) ? result : null;

    /// <summary>The saved text, or null when the key is missing or holds anything else.</summary>
    public string? ReadString(string key) =>
        Read()?[key] is JsonValue value && value.TryGetValue<string>(out var result) ? result : null;

    /// <summary>The saved whole number, or null when the key is missing or holds anything else, such as 1.5 or "1".</summary>
    public int? ReadInteger(string key) =>
        Read()?[key] is JsonValue value && value.GetValueKind() == JsonValueKind.Number && value.TryGetValue<int>(out var result)
            ? result : null;

    /// <summary>Saves one value and keeps the others; false when the file could not be written.</summary>
    public bool Write(string key, bool value) => Write(key, JsonValue.Create(value));

    /// <inheritdoc cref="Write(string, bool)" />
    public bool Write(string key, string value) => Write(key, JsonValue.Create(value));

    /// <inheritdoc cref="Write(string, bool)" />
    public bool Write(string key, int value) => Write(key, JsonValue.Create(value));

    private bool Write(string key, JsonNode? value) => Write([KeyValuePair.Create(key, value)]);

    /// <summary>Saves several values in one write and keeps the others; false when the file could not be written.</summary>
    internal bool Write(IEnumerable<KeyValuePair<string, JsonNode?>> values)
    {
        var document = Read() ?? new JsonObject();
        foreach (var (key, value) in values)
            document[key] = value;
        var temporary = _path + ".tmp";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            using (var stream = File.Create(temporary))
            using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
                document.WriteTo(writer);
            File.Move(temporary, _path, overwrite: true);
            return true;
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            try
            {
                File.Delete(temporary);
            }
            catch (Exception cleanup) when (cleanup is IOException or UnauthorizedAccessException)
            {
            }
            return false;
        }
    }

    // The document of the first file that exists; null when there is none, or it cannot be read or is not an object.
    private JsonObject? Read()
    {
        foreach (var path in _legacyPaths.Prepend(_path))
        {
            try
            {
                if (!File.Exists(path))
                    continue;
                var document = JsonNode.Parse(File.ReadAllBytes(path)) as JsonObject;
                _ = document?.Count; // reads the properties now, so a duplicate name fails here
                return document;
            }
            catch (Exception error) when (error is IOException or UnauthorizedAccessException or JsonException
                                              or ArgumentException)
            {
                return null;
            }
        }
        return null;
    }
}

/// <summary>The app icon the user chose: the default simple set, or dot or pixel.</summary>
public enum AppIconStyle
{
    Simple,
    Dot,
    Pixel
}

public static class AppIconStyles
{
    /// <summary>The styles in the order they are offered.</summary>
    public static IReadOnlyList<AppIconStyle> All { get; } = [AppIconStyle.Simple, AppIconStyle.Dot, AppIconStyle.Pixel];

    /// <summary>The saved value, also used in icon file names: simple, dot or pixel.</summary>
    public static string Key(AppIconStyle style) => style switch
    {
        AppIconStyle.Dot => "dot",
        AppIconStyle.Pixel => "pixel",
        _ => "simple"
    };

    /// <summary>The style a saved value names; simple when it is missing, empty or unknown.</summary>
    public static AppIconStyle Parse(string? key) => key switch
    {
        "dot" => AppIconStyle.Dot,
        "pixel" => AppIconStyle.Pixel,
        _ => AppIconStyle.Simple
    };

    /// <summary>The name shown as a swatch's tooltip and given to assistive technology.</summary>
    public static string Name(AppIconStyle style) => style switch
    {
        AppIconStyle.Dot => "Dot",
        AppIconStyle.Pixel => "Pixel",
        _ => "Simple"
    };
}

/// <summary>Stores which app icon the user chose.</summary>
public interface IAppIconSettings
{
    /// <summary>The saved style; <see cref="AppIconStyle.Simple"/> when nothing usable is saved.</summary>
    AppIconStyle Load();

    /// <summary>Saves the style; false when it could not be saved.</summary>
    bool Save(AppIconStyle style);
}

/// <summary>Keeps the icon style as "iconStyle" in the app's settings file, beside its other settings.</summary>
public sealed class AppIconSettingsFile : IAppIconSettings
{
    private const string Key = "iconStyle";
    private readonly AppSettingsFile _file;

    public AppIconSettingsFile(AppSettingsFile file) => _file = file ?? throw new ArgumentNullException(nameof(file));

    public AppIconStyle Load() => AppIconStyles.Parse(_file.ReadString(Key));

    public bool Save(AppIconStyle style) => _file.Write(Key, AppIconStyles.Key(style));
}

/// <summary>
/// The app's icons: one multi-size ICO per style, Assets/AppIcons/&lt;app&gt;-&lt;style&gt;.ico in the app's assembly.
/// Each file is read once per process.
/// </summary>
public sealed class AppIconAssets
{
    private static readonly ConcurrentDictionary<Uri, WindowIcon> s_windowIcons = new();
    private static readonly ConditionalWeakTable<WindowIcon, Uri> s_windowIconFiles = new();
    private static readonly ConcurrentDictionary<Uri, byte[]> s_files = new();
    private static readonly ConcurrentDictionary<(Uri, int), Bitmap> s_bitmaps = new();
    private readonly string _assemblyName;
    private readonly string _appKey;

    /// <param name="assemblyName">The assembly that holds the icons, for example "NoZip".</param>
    /// <param name="appKey">The icons' file name prefix, for example "nozip".</param>
    public AppIconAssets(string assemblyName, string appKey)
    {
        _assemblyName = assemblyName ?? throw new ArgumentNullException(nameof(assemblyName));
        _appKey = appKey ?? throw new ArgumentNullException(nameof(appKey));
    }

    public Uri GetUri(AppIconStyle style) =>
        new($"avares://{_assemblyName}/Assets/AppIcons/{_appKey}-{AppIconStyles.Key(style)}.ico");

    /// <summary>The window and taskbar icon; the system picks the frame for each size.</summary>
    public WindowIcon GetWindowIcon(AppIconStyle style) => s_windowIcons.GetOrAdd(GetUri(style), uri =>
    {
        using var stream = AssetLoader.Open(uri);
        var icon = new WindowIcon(stream);
        s_windowIconFiles.AddOrUpdate(icon, uri);
        return icon;
    });

    /// <summary>
    /// The frame for an image <paramref name="size"/> wide at <paramref name="scaling"/>: the smallest frame at least
    /// as wide as the image is on the screen, drawn for that size, or the largest when none is. Images such as the brand
    /// row show it as it is instead of scaling the 256 frame down. Each frame is read once.
    /// </summary>
    public Bitmap GetBitmap(AppIconStyle style, double size, double scaling) => GetBitmap(GetUri(style), Pixels(size, scaling));

    /// <summary>
    /// The frame for <paramref name="pixels"/> of a window icon <see cref="GetWindowIcon"/> made, chosen as for the
    /// style; null for any other icon.
    /// </summary>
    public static Bitmap? GetBitmap(WindowIcon icon, int pixels) =>
        s_windowIconFiles.TryGetValue(icon, out var uri) ? GetBitmap(uri, pixels) : null;

    private static Bitmap GetBitmap(Uri uri, int pixels)
    {
        var file = s_files.GetOrAdd(uri, key =>
        {
            using var stream = AssetLoader.Open(key);
            using var memory = new MemoryStream();
            stream.CopyTo(memory);
            return memory.ToArray();
        });
        var frame = Frame(file, pixels);
        return s_bitmaps.GetOrAdd((uri, frame.Width), _ => Decode(file, frame));
    }

    /// <summary>The device pixels of an image <paramref name="size"/> wide at <paramref name="scaling"/>.</summary>
    public static int Pixels(double size, double scaling) =>
        double.IsFinite(size) && size > 0 ? (int)Math.Ceiling(size * scaling - 0.01) : int.MaxValue;

    // The entry of the ICO's directory for `pixels`; each gives the frame's width (0 for 256), length and offset.
    private static (int Width, int Length, int Offset) Frame(byte[] file, int pixels)
    {
        (int Width, int Length, int Offset)? best = null;
        var count = BinaryPrimitives.ReadUInt16LittleEndian(file.AsSpan(4));
        for (var i = 0; i < count; i++)
        {
            var entry = file.AsSpan(6 + 16 * i);
            var frame = (Width: entry[0] == 0 ? 256 : entry[0], Length: BinaryPrimitives.ReadInt32LittleEndian(entry[8..]),
                Offset: BinaryPrimitives.ReadInt32LittleEndian(entry[12..]));
            if (best is not { } chosen || (chosen.Width < pixels ? frame.Width > chosen.Width
                    : frame.Width >= pixels && frame.Width < chosen.Width))
                best = frame;
        }
        return best ?? throw new InvalidDataException("The icon has no frames.");
    }

    // A PNG frame decodes as it is. A BMP frame, as the icons are generated, is a BITMAPINFOHEADER and 32-bit BGRA rows
    // with straight alpha, bottom row first; the AND mask after them adds nothing to the alpha.
    private static Bitmap Decode(byte[] file, (int Width, int Length, int Offset) frame)
    {
        var data = file.AsSpan(frame.Offset, frame.Length);
        if (data is [0x89, 0x50, 0x4E, 0x47, ..])
        {
            using var png = new MemoryStream(file, frame.Offset, frame.Length);
            return new Bitmap(png);
        }
        var header = BinaryPrimitives.ReadInt32LittleEndian(data);
        var width = BinaryPrimitives.ReadInt32LittleEndian(data[4..]);
        var height = BinaryPrimitives.ReadInt32LittleEndian(data[8..]) / 2;
        if (BinaryPrimitives.ReadUInt16LittleEndian(data[14..]) != 32)
        {
            using var ico = new MemoryStream(file);
            return new Bitmap(ico);
        }
        var bitmap = new WriteableBitmap(new PixelSize(width, height), new Vector(96, 96), PixelFormat.Bgra8888,
            AlphaFormat.Unpremul);
        using var buffer = bitmap.Lock();
        for (var y = 0; y < height; y++)
            Marshal.Copy(file, frame.Offset + header + (height - 1 - y) * width * 4, buffer.Address + y * buffer.RowBytes,
                width * 4);
        return bitmap;
    }
}
