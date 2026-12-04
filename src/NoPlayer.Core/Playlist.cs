using System.Collections.ObjectModel;

namespace NoPlayer.Core;

public enum PlaylistRepeat { Off, All, One }

/// <summary>An ordered collection of local files. Call from the UI thread.</summary>
public sealed class Playlist
{
    private readonly List<string> _items = [];
    private readonly List<string> _order = [];
    private readonly ReadOnlyCollection<string> _view;
    private readonly Random _random;
    private bool _shuffle;
    private PlaylistRepeat _repeat;

    public Playlist() : this(Random.Shared) { }

    internal Playlist(Random random)
    {
        _random = random;
        _view = _items.AsReadOnly();
    }

    public IReadOnlyList<string> Items => _view;
    public int CurrentIndex { get; private set; } = -1;
    public int Count => _items.Count;
    public string? CurrentPath => CurrentIndex < 0 ? null : _items[CurrentIndex];
    public PlaylistRepeat Repeat
    {
        get => _repeat;
        set
        {
            if (!Enum.IsDefined(value))
                throw new ArgumentOutOfRangeException(nameof(value));
            _repeat = value;
        }
    }
    public bool Shuffle
    {
        get => _shuffle;
        set
        {
            if (_shuffle == value)
                return;
            _shuffle = value;
            RebuildOrder();
        }
    }
    public bool CanNext => Neighbor(1) is not null;
    public bool CanPrevious => Neighbor(-1) is not null;

    public void Add(string path) => Add([path]);

    public void Add(IEnumerable<string> paths)
    {
        var additions = Validate(paths);
        var existing = new HashSet<string>(_items, LocalFile.Comparer);
        var added = additions.Where(existing.Add).ToArray();
        _items.AddRange(added);
        if (CurrentIndex == -1 && _items.Count != 0)
            CurrentIndex = 0;
        foreach (var path in added)
        {
            var index = _shuffle ? _random.Next(OrderIndex + 1, _order.Count + 1) : _order.Count;
            _order.Insert(index, path);
        }
    }

    public void Replace(IEnumerable<string> paths)
    {
        var replacements = Validate(paths);
        _items.Clear();
        _items.AddRange(replacements);
        CurrentIndex = _items.Count == 0 ? -1 : 0;
        RebuildOrder();
    }

    public string Select(int index)
    {
        ValidateIndex(index);
        CurrentIndex = index;
        return _items[index];
    }

    public string? Next() => Move(1);

    public string? Previous() => Move(-1);

    /// <summary>Single-item repeat applies to natural playback completion, not the user's Next command.</summary>
    public string? NextAfterEnd() => Repeat == PlaylistRepeat.One ? CurrentPath : Next();

    public void RemoveAt(int index)
    {
        ValidateIndex(index);
        _order.Remove(_items[index]);
        _items.RemoveAt(index);
        if (_items.Count == 0)
            CurrentIndex = -1;
        else if (index < CurrentIndex)
            CurrentIndex--;
        else if (CurrentIndex >= _items.Count)
            CurrentIndex = _items.Count - 1;
    }

    public void Clear()
    {
        _items.Clear();
        _order.Clear();
        CurrentIndex = -1;
    }

    private int OrderIndex => CurrentPath is { } path
        ? _order.FindIndex(item => LocalFile.Comparer.Equals(item, path)) : -1;

    private string? Neighbor(int direction)
    {
        if (CurrentIndex < 0)
            return null;
        var index = OrderIndex + direction;
        if (Repeat == PlaylistRepeat.All)
            index = (index + _order.Count) % _order.Count;
        return (uint)index < (uint)_order.Count ? _order[index] : null;
    }

    private string? Move(int direction)
    {
        var path = Neighbor(direction);
        return path is null ? null : Select(_items.FindIndex(item => LocalFile.Comparer.Equals(item, path)));
    }

    private void RebuildOrder()
    {
        _order.Clear();
        _order.AddRange(_items);
        if (!_shuffle || _order.Count == 0)
            return;
        // Keep the playing file first; shuffling never changes the list displayed to the user.
        (_order[0], _order[CurrentIndex]) = (_order[CurrentIndex], _order[0]);
        for (var i = _order.Count - 1; i > 1; i--)
        {
            var next = _random.Next(1, i + 1);
            (_order[i], _order[next]) = (_order[next], _order[i]);
        }
    }

    private static string[] Validate(IEnumerable<string> paths)
    {
        ArgumentNullException.ThrowIfNull(paths);
        return paths.Select(LocalFile.RequireExisting).Distinct(LocalFile.Comparer).ToArray();
    }

    private void ValidateIndex(int index)
    {
        if ((uint)index >= (uint)_items.Count)
            throw new ArgumentOutOfRangeException(nameof(index), "Choose an item in the playlist.");
    }
}
