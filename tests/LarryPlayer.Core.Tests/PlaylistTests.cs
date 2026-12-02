namespace LarryPlayer.Core.Tests;

public sealed class PlaylistTests
{
    [Fact]
    public void EmptyPlaylistHasNoSelectionAndDoesNotWrap()
    {
        var playlist = new Playlist();
        Assert.Empty(playlist.Items);
        Assert.Equal(-1, playlist.CurrentIndex);
        Assert.Null(playlist.CurrentPath);
        Assert.Null(playlist.Next());
        Assert.Null(playlist.Previous());
        Assert.Throws<ArgumentOutOfRangeException>(() => playlist.Select(0));
        Assert.Throws<ArgumentOutOfRangeException>(() => playlist.RemoveAt(0));
    }

    [Fact]
    public void AdditionNormalizesAndDeduplicatesPathsInOrder()
    {
        using var files = new TestFiles();
        var first = files.Write("first.mp4");
        var second = files.Write("second.mkv");
        var playlist = new Playlist();

        playlist.Add([first, files.PathFor("folder/../first.mp4"), second, first]);

        Assert.Equal([first, second], playlist.Items);
        Assert.Equal(2, playlist.Count);
        Assert.Equal(0, playlist.CurrentIndex);
        Assert.Equal(first, playlist.CurrentPath);
    }

    [Fact]
    public void NavigationKeepsSelectionAtEachBoundary()
    {
        using var files = new TestFiles();
        var first = files.Write("first.mp4");
        var second = files.Write("second.mp4");
        var playlist = new Playlist();
        playlist.Add([first, second]);

        Assert.Null(playlist.Previous());
        Assert.Equal(second, playlist.Next());
        Assert.Null(playlist.Next());
        Assert.Equal(second, playlist.CurrentPath);
        Assert.Equal(first, playlist.Previous());
        Assert.Equal(second, playlist.Select(1));
        Assert.Throws<ArgumentOutOfRangeException>(() => playlist.Select(-1));
        Assert.Throws<ArgumentOutOfRangeException>(() => playlist.Select(2));
    }

    [Fact]
    public void InvalidBatchDoesNotPartiallyChangeThePlaylist()
    {
        using var files = new TestFiles();
        var first = files.Write("first.mp4");
        var second = files.Write("second.mp4");
        var playlist = new Playlist();
        playlist.Add(first);

        Assert.Throws<FileNotFoundException>(() => playlist.Add([second, files.PathFor("missing.mp4")]));
        Assert.Throws<FileNotFoundException>(() => playlist.Replace([second, files.PathFor("missing.mp4")]));
        Assert.Equal([first], playlist.Items);
        Assert.Equal(first, playlist.CurrentPath);
        Assert.Throws<ArgumentException>(() => playlist.Add(files.Root));
        Assert.Throws<ArgumentException>(() => playlist.Add("https://example.com/movie.mp4"));
        Assert.Throws<ArgumentException>(() => playlist.Add(""));
        Assert.Throws<ArgumentNullException>(() => playlist.Add((IEnumerable<string>)null!));
    }

    [Fact]
    public void RemovalPreservesTheCurrentItemOrSelectsItsSuccessor()
    {
        using var files = new TestFiles();
        var paths = Enumerable.Range(0, 4).Select(i => files.Write($"{i}.mp4")).ToArray();
        var playlist = new Playlist();
        playlist.Add(paths);
        playlist.Select(2);

        playlist.RemoveAt(0);
        Assert.Equal(paths[2], playlist.CurrentPath);
        Assert.Equal(1, playlist.CurrentIndex);
        playlist.RemoveAt(1);
        Assert.Equal(paths[3], playlist.CurrentPath);
        playlist.RemoveAt(1);
        Assert.Equal(paths[1], playlist.CurrentPath);
        Assert.Equal(0, playlist.CurrentIndex);
        playlist.RemoveAt(0);
        Assert.Equal(-1, playlist.CurrentIndex);
        Assert.Null(playlist.CurrentPath);
    }

    [Fact]
    public void ReplaceAndClearResetSelection()
    {
        using var files = new TestFiles();
        var first = files.Write("first.mp4");
        var second = files.Write("second.mp4");
        var playlist = new Playlist();
        playlist.Add([first, second]);
        playlist.Select(1);
        playlist.Replace([second, first]);
        Assert.Equal(second, playlist.CurrentPath);
        Assert.Equal(0, playlist.CurrentIndex);
        playlist.Replace([]);
        Assert.Null(playlist.CurrentPath);
        playlist.Add(first);
        playlist.Clear();
        Assert.Empty(playlist.Items);
        Assert.Equal(-1, playlist.CurrentIndex);
    }
}
