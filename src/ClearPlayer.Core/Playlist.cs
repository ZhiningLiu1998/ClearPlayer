using System.Collections.ObjectModel;

namespace ClearPlayer.Core;

/// <summary>An ordered collection of local files. Call from the UI thread.</summary>
public sealed class Playlist
{
    private readonly List<string> _items = [];
    private readonly ReadOnlyCollection<string> _view;

    public Playlist() => _view = _items.AsReadOnly();

    public IReadOnlyList<string> Items => _view;
    public int CurrentIndex { get; private set; } = -1;
    public int Count => _items.Count;
    public string? CurrentPath => CurrentIndex < 0 ? null : _items[CurrentIndex];

    public void Add(string path) => Add([path]);

    public void Add(IEnumerable<string> paths)
    {
        var additions = Validate(paths);
        var existing = new HashSet<string>(_items, LocalFile.Comparer);
        _items.AddRange(additions.Where(existing.Add));
        if (CurrentIndex == -1 && _items.Count != 0)
            CurrentIndex = 0;
    }

    public void Replace(IEnumerable<string> paths)
    {
        var replacements = Validate(paths);
        _items.Clear();
        _items.AddRange(replacements);
        CurrentIndex = _items.Count == 0 ? -1 : 0;
    }

    public string Select(int index)
    {
        ValidateIndex(index);
        CurrentIndex = index;
        return _items[index];
    }

    public string? Next() => CurrentIndex + 1 < _items.Count ? Select(CurrentIndex + 1) : null;

    public string? Previous() => CurrentIndex > 0 ? Select(CurrentIndex - 1) : null;

    public void RemoveAt(int index)
    {
        ValidateIndex(index);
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
        CurrentIndex = -1;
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
