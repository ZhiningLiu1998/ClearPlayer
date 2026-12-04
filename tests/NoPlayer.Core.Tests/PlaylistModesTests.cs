namespace NoPlayer.Core.Tests;

public sealed class PlaylistModesTests
{
    [Theory]
    [InlineData(PlaylistRepeat.Off)]
    [InlineData(PlaylistRepeat.All)]
    [InlineData(PlaylistRepeat.One)]
    public void EmptyModesNeverInventASelection(PlaylistRepeat repeat)
    {
        var list = new Playlist { Repeat = repeat, Shuffle = true };
        Assert.False(list.CanNext);
        Assert.False(list.CanPrevious);
        Assert.Null(list.Next());
        Assert.Null(list.Previous());
        Assert.Null(list.NextAfterEnd());
        Assert.Throws<ArgumentOutOfRangeException>(() => list.Repeat = (PlaylistRepeat)100);
    }

    [Fact]
    public void RepeatOneOnlyRepeatsNaturalCompletion()
    {
        using var files = new TestFiles();
        var paths = Enumerable.Range(0, 3).Select(i => files.Write($"{i}.mp4")).ToArray();
        var list = new Playlist { Repeat = PlaylistRepeat.One };
        list.Add(paths);
        Assert.Equal(paths[0], list.NextAfterEnd());
        Assert.Equal(paths[1], list.Next());
        Assert.Equal(paths[1], list.NextAfterEnd());
        Assert.Equal(paths[0], list.Previous());
        list.Select(2);
        Assert.False(list.CanNext);
        Assert.Null(list.Next());
        Assert.Equal(paths[2], list.NextAfterEnd());
    }

    [Fact]
    public void RepeatAllWrapsInBothDirectionsAndKeepsTheDisplayedOrder()
    {
        using var files = new TestFiles();
        var paths = Enumerable.Range(0, 3).Select(i => files.Write($"{i}.mp4")).ToArray();
        var list = new Playlist { Repeat = PlaylistRepeat.All };
        list.Add(paths);
        Assert.True(list.CanPrevious);
        Assert.Equal(paths[2], list.Previous());
        Assert.True(list.CanNext);
        Assert.Equal(paths[0], list.NextAfterEnd());
        Assert.Equal(paths, list.Items);
        list.Repeat = PlaylistRepeat.Off;
        Assert.False(list.CanPrevious);
    }

    [Fact]
    public void ShuffleVisitsEveryFileOnceAndPreviousRetracesThatOrder()
    {
        using var files = new TestFiles();
        var paths = Enumerable.Range(0, 9).Select(i => files.Write($"{i}.mp4")).ToArray();
        var list = new Playlist(new Random(17));
        list.Add(paths);
        list.Select(3);
        list.Shuffle = true;
        var visited = new List<string> { list.CurrentPath! };
        while (list.CanNext)
            visited.Add(list.Next()!);

        Assert.Equal(paths[3], visited[0]);
        Assert.Equal(paths.Length, visited.Count);
        Assert.Equal(paths.Length, visited.Distinct().Count());
        Assert.Equal(paths.Order(), visited.Order());
        Assert.Equal(paths, list.Items);
        Assert.Null(list.Next());
        for (var i = visited.Count - 2; i >= 0; i--)
            Assert.Equal(visited[i], list.Previous());
        Assert.Null(list.Previous());
        list.Repeat = PlaylistRepeat.All;
        Assert.Equal(visited[^1], list.Previous());
        Assert.Equal(visited[0], list.Next());
        list.Shuffle = false;
        Assert.Equal(paths[3], list.CurrentPath);
        Assert.Equal(paths[4], list.Next());
    }

    [Fact]
    public void EditingAShuffledListKeepsThePlayingFileAndRemainingOrderUsable()
    {
        using var files = new TestFiles();
        var paths = Enumerable.Range(0, 7).Select(i => files.Write($"{i}.mp4")).ToArray();
        var list = new Playlist(new Random(23)) { Shuffle = true };
        list.Add(paths.Take(5));
        var first = list.CurrentPath;
        var second = list.Next();
        list.Add(paths.Skip(5));
        Assert.Equal(second, list.CurrentPath);
        Assert.Equal(first, list.Previous());
        Assert.Equal(second, list.Next());
        list.RemoveAt(list.Items.ToList().IndexOf(first!));
        Assert.Equal(second, list.CurrentPath);
        var remaining = new HashSet<string> { second! };
        while (list.Next() is { } next)
            Assert.True(remaining.Add(next));
        Assert.DoesNotContain(first!, remaining);
        Assert.Contains(paths[5], remaining);
        Assert.Contains(paths[6], remaining);
        list.Clear();
        Assert.Null(list.Next());
        list.Replace(paths.Take(2));
        Assert.Equal(paths[0], list.CurrentPath);
        Assert.Equal(paths[1], list.Next());
    }
}
