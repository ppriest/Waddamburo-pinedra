using System.Collections;
using System.Diagnostics.CodeAnalysis;
using System.Runtime.InteropServices;

namespace Waddamburo.Lumen.Runtime;

/// <summary>
/// Values by name, compared as ordinal strings: an object's properties, a clip's variables and children, the globals. A
/// script looks names up thousands of times a tick. A <see cref="Dictionary{TKey, TValue}"/> divides at each (not every
/// 32-bit ARM has an instruction for that) and calls its comparer; this one masks, the movie's own strings are the same
/// object, and a name asked of several tables is hashed once. Enumerated in the same order as a dictionary: as added, a
/// removed one's place taken by the next.
/// </summary>
internal sealed class NameTable<T> : IEnumerable<KeyValuePair<string, T>>
{
    private struct Entry
    {
        public string? Name; // null: removed
        public uint Hash;
        public int Next;     // the next of its bucket, or of the free places; -1 ends either
        public T Value;
    }

    private int[] _buckets = s_none; // 1-based places in _entries; a power of two long
    private Entry[] _entries = [];
    private int _used;
    private int _free = -1;
    private int _count;
    private static readonly int[] s_none = [0];

    public NameTable(int capacity = 0)
    {
        if (capacity > 0)
            resize((int)System.Numerics.BitOperations.RoundUpToPowerOf2((uint)capacity));
    }

    public int Count => _count;

    public bool TryGetValue(string name, [MaybeNullWhen(false)] out T value) => TryGetValue(name, NameHash.Of(name), out value);

    /// <summary>With the name's <see cref="NameHash"/>, for one asked of several tables.</summary>
    public bool TryGetValue(string name, uint hashed, [MaybeNullWhen(false)] out T value)
    {
        var at = find(name, hashed);
        value = at >= 0 ? _entries[at].Value : default;
        return at >= 0;
    }

    public T? GetValueOrDefault(string name) => TryGetValue(name, out var value) ? value : default;

    public bool ContainsKey(string name) => find(name, NameHash.Of(name)) >= 0;

    public T this[string name]
    {
        get => TryGetValue(name, out var value) ? value : throw new KeyNotFoundException($"There is no '{name}'.");
        set
        {
            var hashed = NameHash.Of(name);
            var at = find(name, hashed);
            if (at >= 0)
                _entries[at].Value = value;
            else
                add(name, hashed, value);
        }
    }

    public bool TryAdd(string name, T value)
    {
        var hashed = NameHash.Of(name);
        if (find(name, hashed) >= 0)
            return false;
        add(name, hashed, value);
        return true;
    }

    public void Add(string name, T value)
    {
        if (!TryAdd(name, value))
            throw new ArgumentException($"'{name}' is there already.", nameof(name));
    }

    public bool Remove(string name)
    {
        var hashed = NameHash.Of(name);
        ref var link = ref _buckets[hashed & (uint)(_buckets.Length - 1)];
        for (var (at, last) = (link - 1, -1); at >= 0; (last, at) = (at, _entries[at].Next))
        {
            ref var entry = ref _entries[at];
            if (entry.Hash != hashed || !same(entry.Name!, name))
                continue;
            if (last < 0)
                link = entry.Next + 1;
            else
                _entries[last].Next = entry.Next;
            entry = new Entry { Next = _free };
            _free = at;
            _count--;
            return true;
        }
        return false;
    }

    public void Clear()
    {
        Array.Clear(_buckets);
        Array.Clear(_entries);
        (_used, _free, _count) = (0, -1, 0);
    }

    public IEnumerator<KeyValuePair<string, T>> GetEnumerator()
    {
        for (var at = 0; at < _used; at++)
            if (_entries[at].Name is { } name)
                yield return new(name, _entries[at].Value);
    }

    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

    private int find(string name, uint hashed)
    {
        var entries = _entries;
        for (var at = _buckets[hashed & (uint)(_buckets.Length - 1)] - 1; (uint)at < (uint)entries.Length;)
        {
            ref var entry = ref entries[at];
            if (entry.Hash == hashed && same(entry.Name!, name))
                return at;
            at = entry.Next;
        }
        return -1;
    }

    private static bool same(string one, string other) =>
        ReferenceEquals(one, other) || one.Length == other.Length && one.AsSpan().SequenceEqual(other);

    private void add(string name, uint hashed, T value)
    {
        int at;
        if (_free >= 0)
            (at, _free) = (_free, _entries[_free].Next);
        else
        {
            if (_used == _entries.Length)
                resize(Math.Max(4, _used * 2));
            at = _used++;
        }
        ref var link = ref _buckets[hashed & (uint)(_buckets.Length - 1)];
        _entries[at] = new Entry { Name = name, Hash = hashed, Next = link - 1, Value = value };
        link = at + 1;
        _count++;
    }

    // Only when every place is used (none is free).
    private void resize(int size)
    {
        Array.Resize(ref _entries, size);
        _buckets = new int[size];
        for (var at = 0; at < _used; at++)
        {
            ref var link = ref _buckets[_entries[at].Hash & (uint)(size - 1)];
            _entries[at].Next = link - 1;
            link = at + 1;
        }
    }
}

/// <summary>What a <see cref="NameTable{T}"/> knows a name by.</summary>
internal static class NameHash
{
    public static uint Of(string name)
    {
        var hashed = (uint)name.Length;
        foreach (var pair in MemoryMarshal.Cast<char, uint>(name.AsSpan()))
            hashed = (hashed ^ pair) * 0x9E3779B1;
        if ((name.Length & 1) != 0)
            hashed = (hashed ^ name[^1]) * 0x9E3779B1;
        return hashed ^ hashed >> 15; // the high bits are the mixed ones, the low ones choose the bucket
    }
}
