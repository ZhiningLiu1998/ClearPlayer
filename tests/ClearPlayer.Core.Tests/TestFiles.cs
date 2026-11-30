namespace ClearPlayer.Core.Tests;

internal sealed class TestFiles : IDisposable
{
    internal string Root { get; } = Path.Combine(Path.GetTempPath(), "ClearPlayer.Tests", Guid.NewGuid().ToString("N"));

    internal TestFiles() => Directory.CreateDirectory(Root);
    internal string PathFor(string name) => Path.Combine(Root, name);

    internal string Write(string name, string contents = "")
    {
        var path = PathFor(name);
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllText(path, contents);
        return path;
    }

    internal string Wave(string name, int seconds)
    {
        var path = PathFor(name);
        const int sampleRate = 8_000;
        var dataLength = seconds * sampleRate * sizeof(short);
        using var writer = new BinaryWriter(File.Create(path));
        writer.Write("RIFF"u8);
        writer.Write(36 + dataLength);
        writer.Write("WAVEfmt "u8);
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)1);
        writer.Write(sampleRate);
        writer.Write(sampleRate * sizeof(short));
        writer.Write((short)sizeof(short));
        writer.Write((short)16);
        writer.Write("data"u8);
        writer.Write(dataLength);
        for (var sample = 0; sample < dataLength / sizeof(short); sample++)
            writer.Write((short)(Math.Sin(2 * Math.PI * 440 * sample / sampleRate) * 2_000));
        return path;
    }

    public void Dispose() => Directory.Delete(Root, recursive: true);
}
