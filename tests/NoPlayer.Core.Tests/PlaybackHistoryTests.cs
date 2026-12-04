using System.Text.Json;

namespace NoPlayer.Core.Tests;

public sealed class PlaybackHistoryTests
{
    [Fact]
    public void SavedPositionSurvivesReloadAndPathNormalization()
    {
        using var files = new TestFiles();
        var storage = files.PathFor("settings/history.json");
        var media = files.PathFor("video.mp4");
        var history = new PlaybackHistory(storage);
        Assert.Equal(0, history.GetResumePosition(media));
        Assert.False(File.Exists(storage));

        history.Save(media, 12_000, 120_000);

        var reloaded = new PlaybackHistory(storage);
        Assert.Equal(12_000, reloaded.GetResumePosition(files.PathFor("sub/../video.mp4")));
        Assert.Empty(Directory.GetFiles(Path.GetDirectoryName(storage)!, "*.tmp"));
    }

    [Theory]
    [InlineData(0, 60_000, 0)]
    [InlineData(4_999, 60_000, 0)]
    [InlineData(5_000, 60_000, 5_000)]
    [InlineData(49_999, 60_000, 49_999)]
    [InlineData(50_000, 60_000, 0)]
    [InlineData(60_000, 60_000, 0)]
    [InlineData(65_000, 60_000, 0)]
    [InlineData(8_000, 0, 8_000)]
    public void ResumeSkipsTheBeginningAndCompletedFiles(long position, long duration, long expected)
    {
        using var files = new TestFiles();
        var history = new PlaybackHistory(files.PathFor("history.json"));
        var media = files.PathFor("movie.mp4");
        history.Save(media, 20_000, 100_000);
        history.Save(media, position, duration);
        Assert.Equal(expected, new PlaybackHistory(files.PathFor("history.json")).GetResumePosition(media));
    }

    [Fact]
    public void InvalidValuesLeaveTheStoredPositionUntouched()
    {
        using var files = new TestFiles();
        var storage = files.PathFor("history.json");
        var history = new PlaybackHistory(storage);
        var media = files.PathFor("movie.mp4");
        history.Save(media, 20_000, 100_000);

        Assert.Throws<ArgumentOutOfRangeException>(() => history.Save(media, -1, 100_000));
        Assert.Throws<ArgumentOutOfRangeException>(() => history.Save(media, 20_000, -1));
        Assert.Throws<ArgumentException>(() => history.Save("", 20_000, 100_000));
        Assert.Equal(20_000, new PlaybackHistory(storage).GetResumePosition(media));
    }

    [Theory]
    [InlineData("broken json")]
    [InlineData("null")]
    [InlineData("[null]")]
    [InlineData("[{\"Path\":null,\"PositionMs\":10000,\"DurationMs\":100000}]")]
    public void InvalidHistoryDoesNotPreventFutureSaves(string content)
    {
        using var files = new TestFiles();
        var storage = files.Write("history.json", content);
        var history = new PlaybackHistory(storage);
        var media = files.PathFor("movie.mp4");
        Assert.Equal(0, history.GetResumePosition(media));
        history.Save(media, 20_000, 100_000);
        Assert.Equal(20_000, new PlaybackHistory(storage).GetResumePosition(media));
    }

    [Fact]
    public void RemovePersistsAndIsSafeForAnUnknownPath()
    {
        using var files = new TestFiles();
        var storage = files.PathFor("history.json");
        var history = new PlaybackHistory(storage);
        var media = files.PathFor("movie.mp4");
        history.Remove(media);
        Assert.False(File.Exists(storage));
        history.Save(media, 20_000, 100_000);
        history.Remove(media);
        Assert.Equal(0, new PlaybackHistory(storage).GetResumePosition(media));
    }

    [Fact]
    public void WriteFailureIsReportedAndDoesNotChangeMemoryOrLeaveTemporaryFiles()
    {
        using var files = new TestFiles();
        var parentFile = files.Write("not-a-directory");
        var history = new PlaybackHistory(Path.Combine(parentFile, "history.json"));
        var media = files.PathFor("movie.mp4");

        Assert.ThrowsAny<IOException>(() => history.Save(media, 20_000, 100_000));
        Assert.Equal(0, history.GetResumePosition(media));
        Assert.Empty(Directory.GetFiles(files.Root, "*.tmp"));
    }

    [Fact]
    public void HistoryRetainsOnlyTheMostRecentTwoHundredFiles()
    {
        using var files = new TestFiles();
        var storage = files.PathFor("history.json");
        var history = new PlaybackHistory(storage);
        for (var i = 0; i < 205; i++)
            history.Save(files.PathFor($"{i}.mp4"), 20_000, 100_000);
        history = new PlaybackHistory(storage);
        Assert.Equal(0, history.GetResumePosition(files.PathFor("0.mp4")));
        Assert.Equal(20_000, history.GetResumePosition(files.PathFor("204.mp4")));
        using var document = JsonDocument.Parse(File.ReadAllText(storage));
        Assert.Equal(200, document.RootElement.GetArrayLength());
    }

    [Fact]
    public void LegacyHistoryIsReadWithoutWritingAndNextSaveUsesTheNewLocation()
    {
        using var files = new TestFiles();
        var legacy = files.PathFor("ClearPlayer/history.json");
        var current = files.PathFor("NoPlayer/history.json");
        var first = files.PathFor("first.mp4");
        var second = files.PathFor("second.mp4");
        new PlaybackHistory(legacy).Save(first, 20_000, 100_000);
        var original = File.ReadAllBytes(legacy);

        var history = new PlaybackHistory(current, legacy);

        Assert.Equal(20_000, history.GetResumePosition(first));
        Assert.False(File.Exists(current));
        history.Save(second, 30_000, 100_000);
        var reloaded = new PlaybackHistory(current, legacy);
        Assert.Equal(20_000, reloaded.GetResumePosition(first));
        Assert.Equal(30_000, reloaded.GetResumePosition(second));
        Assert.Equal(original, File.ReadAllBytes(legacy));
    }

    [Fact]
    public void CurrentHistoryTakesPrecedenceOverLegacyHistory()
    {
        using var files = new TestFiles();
        var legacy = files.PathFor("ClearPlayer/history.json");
        var current = files.PathFor("NoPlayer/history.json");
        var media = files.PathFor("movie.mp4");
        new PlaybackHistory(legacy).Save(media, 20_000, 100_000);
        new PlaybackHistory(current).Save(media, 40_000, 100_000);

        Assert.Equal(40_000, new PlaybackHistory(current, legacy).GetResumePosition(media));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("null")]
    [InlineData("broken json")]
    public void EmptyOrInvalidCurrentHistoryDoesNotRestoreOldEntries(string contents)
    {
        using var files = new TestFiles();
        var legacy = files.PathFor("ClearPlayer/history.json");
        var current = files.Write("NoPlayer/history.json", contents);
        var media = files.PathFor("movie.mp4");
        new PlaybackHistory(legacy).Save(media, 20_000, 100_000);

        Assert.Equal(0, new PlaybackHistory(current, legacy).GetResumePosition(media));
        Assert.Equal(contents, File.ReadAllText(current));
    }

    [Fact]
    public void RemovingALegacyPositionDoesNotRestoreItOnNextStartup()
    {
        using var files = new TestFiles();
        var legacy = files.PathFor("ClearPlayer/history.json");
        var current = files.PathFor("NoPlayer/history.json");
        var media = files.PathFor("movie.mp4");
        new PlaybackHistory(legacy).Save(media, 20_000, 100_000);
        var original = File.ReadAllBytes(legacy);

        new PlaybackHistory(current, legacy).Remove(media);

        Assert.Equal(0, new PlaybackHistory(current, legacy).GetResumePosition(media));
        Assert.Equal(original, File.ReadAllBytes(legacy));
    }

    [Fact]
    public void InvalidLegacyHistoryDoesNotPreventSavingInTheNewLocation()
    {
        using var files = new TestFiles();
        var legacy = files.Write("ClearPlayer/history.json", "broken json");
        var current = files.PathFor("NoPlayer/history.json");
        var media = files.PathFor("movie.mp4");
        var history = new PlaybackHistory(current, legacy);

        Assert.Equal(0, history.GetResumePosition(media));
        history.Save(media, 20_000, 100_000);
        Assert.Equal(20_000, new PlaybackHistory(current, legacy).GetResumePosition(media));
        Assert.Equal("broken json", File.ReadAllText(legacy));
    }

    [Fact]
    public void LarryHistoryWinsOverClearHistoryAndBothLegacyFilesStayUnchanged()
    {
        using var files = new TestFiles();
        var current = files.PathFor("NoPlayer/history.json");
        var larry = files.PathFor("LarryPlayer/history.json");
        var clear = files.PathFor("ClearPlayer/history.json");
        var media = files.PathFor("movie.mp4");
        new PlaybackHistory(larry).Save(media, 30_000, 100_000);
        new PlaybackHistory(clear).Save(media, 20_000, 100_000);
        var larryBytes = File.ReadAllBytes(larry);
        var clearBytes = File.ReadAllBytes(clear);

        var history = new PlaybackHistory(current, larry, clear);
        Assert.Equal(30_000, history.GetResumePosition(media));
        Assert.False(File.Exists(current));
        history.Save(media, 40_000, 100_000);

        Assert.Equal(40_000, new PlaybackHistory(current, larry, clear).GetResumePosition(media));
        Assert.Equal(larryBytes, File.ReadAllBytes(larry));
        Assert.Equal(clearBytes, File.ReadAllBytes(clear));
    }

    [Fact]
    public void ClearHistoryIsUsedWhenNeitherNewerLocationExists()
    {
        using var files = new TestFiles();
        var current = files.PathFor("NoPlayer/history.json");
        var larry = files.PathFor("LarryPlayer/history.json");
        var clear = files.PathFor("ClearPlayer/history.json");
        var media = files.PathFor("movie.mp4");
        new PlaybackHistory(clear).Save(media, 20_000, 100_000);

        Assert.Equal(20_000, new PlaybackHistory(current, larry, clear).GetResumePosition(media));
        Assert.False(File.Exists(current));
        Assert.False(File.Exists(larry));
    }

    [Theory]
    [InlineData("[]")]
    [InlineData("broken json")]
    public void ExistingLarryHistoryDoesNotResurrectOlderClearEntries(string contents)
    {
        using var files = new TestFiles();
        var current = files.PathFor("NoPlayer/history.json");
        var larry = files.Write("LarryPlayer/history.json", contents);
        var clear = files.PathFor("ClearPlayer/history.json");
        var media = files.PathFor("movie.mp4");
        new PlaybackHistory(clear).Save(media, 20_000, 100_000);

        Assert.Equal(0, new PlaybackHistory(current, larry, clear).GetResumePosition(media));
        Assert.Equal(contents, File.ReadAllText(larry));
        Assert.False(File.Exists(current));
    }
}
