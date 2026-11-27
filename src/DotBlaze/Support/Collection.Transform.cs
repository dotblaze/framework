using System.Collections;

namespace DotBlaze.Support;

public partial class Collection<T>
{
    public Collection<T> Take(int count) => New(() => count < 0 ? Pairs().TakeLast(checked(-count)) : Pairs().Take(count));
    public Collection<T> Skip(int count) => items is null && count < 0 ? New(() => Pairs().SkipWhile(_ => true)) : Slice(count);
    public Collection<T> Slice(int offset, int? length = null) => New(() =>
    {
        var source = offset < 0 ? Pairs().TakeLast(checked(-offset)) : Pairs().Skip(offset);
        return length switch { null => source, < 0 => source.SkipLast(checked(-length.Value)), _ => source.Take(length.Value) };
    });
    public Collection<T> ForPage(int page, int perPage) => Slice(Math.Max(0, (page - 1) * perPage), perPage);
    public Collection<T> TakeWhile(Func<T, bool> callback) => New(() => Pairs().TakeWhile(p => callback(p.Value)));
    public Collection<T> TakeWhile(Func<T, object, bool> callback) => New(() => Pairs().TakeWhile(p => callback(p.Value, p.Key)));
    public Collection<T> TakeUntil(Func<T, bool> callback) => TakeWhile(v => !callback(v));
    public Collection<T> TakeUntil(object? value) => TakeUntil(v => CollectionValues.Equal(v, value));
    public Collection<T> TakeWhile(object? value) => TakeWhile(v => CollectionValues.Equal(v, value));
    public Collection<T> SkipWhile(Func<T, bool> callback) => New(() => Pairs().SkipWhile(p => callback(p.Value)));
    public Collection<T> SkipWhile(Func<T, object, bool> callback) => New(() => Pairs().SkipWhile(p => callback(p.Value, p.Key)));
    public Collection<T> SkipWhile(object? value) => SkipWhile(v => CollectionValues.Equal(v, value));
    public Collection<T> SkipUntil(Func<T, bool> callback) => SkipWhile(v => !callback(v));
    public Collection<T> SkipUntil(object? value) => SkipUntil(v => CollectionValues.Equal(v, value));
    public Collection<T> Nth(int step, int offset = 0)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(step, 1);
        return Sequence(() => Slice(offset).Where((_, i) => i % step == 0));
    }
    public Collection<T> Reverse() => New(() => Pairs().Reverse());
    public Collection<T> Multiply(int multiplier) => Sequence(() => Enumerable.Range(0, Math.Max(0, multiplier)).SelectMany(_ => this));
    public Collection<T> Pad(int size, T value) => New(() =>
    {
        if (items is null && size >= 0) return Padded(size, value);
        var source = Collect();
        if (source.Count >= Math.Abs((long)size)) return source.Pairs();
        var padding = Enumerable.Repeat(value, Math.Max(0, checked(Math.Abs(size)) - source.Count));
        return size < 0 ? new Collection<T>(padding).Merge(source).Pairs() : source.Merge(padding).Pairs();
    });
    IEnumerable<KeyValuePair<object, T>> Padded(int size, T value)
    {
        long next = 0;
        var count = 0;
        foreach (var p in Pairs())
        {
            yield return p;
            count++;
            if (CollectionValues.NumericKey(p.Key)) next = Math.Max(next, Convert.ToInt64(p.Key) + 1);
        }
        while (count++ < size) yield return new(CollectionValues.Key(next++), value);
    }

    public Collection<Collection<T>> Chunk(int size, bool preserveKeys = true) => Sequence(() =>
        size <= 0 ? [] : Pairs().Chunk(size).Select(p =>
        {
            var chunk = preserveKeys ? FromPairs(p) : new Collection<T>(p.Select(x => x.Value));
            return items is null ? chunk.Lazy() : chunk;
        }));
    public Collection<Collection<T>> ChunkWhile(Func<T, object, Collection<T>, bool> callback) => Sequence(() => Chunks(callback));
    IEnumerable<Collection<T>> Chunks(Func<T, object, Collection<T>, bool> callback)
    {
        var chunk = new Collection<T>();
        foreach (var p in Pairs())
        {
            if (chunk.IsNotEmpty() && !callback(p.Value, p.Key, chunk)) { yield return items is null ? chunk.Lazy() : chunk; chunk = new(); }
            chunk.Put(p.Key, p.Value);
        }
        if (chunk.IsNotEmpty()) yield return items is null ? chunk.Lazy() : chunk;
    }
    public Collection<Collection<T>> ChunkBy(Func<T, object?> selector) =>
        ChunkWhile((value, _, chunk) => CollectionValues.Equal(selector(value), selector(chunk.LastOrFail())));
    public Collection<Collection<T>> ChunkBy(string key) => ChunkBy(v => Functions.DataGet(v, key));
    public Collection<Collection<T>> Sliding(int size = 2, int step = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(size, 1);
        ArgumentOutOfRangeException.ThrowIfLessThan(step, 1);
        return Sequence(Windows);
        IEnumerable<Collection<T>> Windows()
        {
            var window = new Queue<KeyValuePair<object, T>>();
            var position = 0;
            foreach (var p in Pairs())
            {
                window.Enqueue(p);
                if (window.Count > size) window.Dequeue();
                if (++position >= size && (position - size) % step == 0) yield return FromPairs(window);
            }
        }
    }
    public Collection<Collection<T>> Split(int numberOfGroups)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(numberOfGroups, 1);
        return Sequence(Groups);
        IEnumerable<Collection<T>> Groups()
        {
            var source = Collect();
            var size = source.Count / numberOfGroups;
            var remainder = source.Count % numberOfGroups;
            var offset = 0;
            for (var i = 0; i < numberOfGroups; i++)
            {
                var length = size + (i < remainder ? 1 : 0);
                if (length == 0) break;
                yield return source.Slice(offset, length).ReindexNumericKeys();
                offset += length;
            }
        }
    }
    public Collection<Collection<T>> SplitIn(int numberOfGroups)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(numberOfGroups, 1);
        return Sequence(() =>
        {
            var source = Collect();
            return source.Chunk((int)Math.Ceiling((double)source.Count / numberOfGroups));
        });
    }

    public Collection<R> Pluck<R>(Func<T, R> selector) => Sequence(() => this.Select(selector));
    public Collection<R> Pluck<R, K>(Func<T, R> value, Func<T, K> key) =>
        New(() => this.Select(v => new KeyValuePair<object, R>(CollectionValues.Key(key(v)), value(v))));
    public Collection<object?> Pluck(string? value, string? key = null) => key is null
        ? Sequence(() => this.Select(v => Functions.DataGet(v, value)))
        : New(() => this.Select(v => new KeyValuePair<object, object?>(CollectionValues.Key(Functions.DataGet(v, key)), Functions.DataGet(v, value))));
    public Collection<T> KeyBy<K>(Func<T, K> key) =>
        New(() => this.Select(v => new KeyValuePair<object, T>(CollectionValues.Key(key(v)), v)));
    public Collection<T> KeyBy<K>(Func<T, object, K> key) =>
        New(() => Pairs().Select(p => new KeyValuePair<object, T>(CollectionValues.Key(key(p.Value, p.Key)), p.Value)));
    public Collection<T> KeyBy(string key) => KeyBy(v => Functions.DataGet(v, key));
    public Collection<Collection<T>> GroupBy(Func<T, object?> key, bool preserveKeys = false) => GroupBy((v, _) => key(v), preserveKeys);
    public Collection<Collection<T>> GroupBy(Func<T, object, object?> key, bool preserveKeys = false) => New(() => Groups(key, preserveKeys));
    IEnumerable<KeyValuePair<object, Collection<T>>> Groups(Func<T, object, object?> key, bool preserveKeys)
    {
        var groups = new OrderedDictionary<object, Collection<T>>();
        foreach (var p in Pairs())
        {
            var value = key(p.Value, p.Key);
            var keys = value is IEnumerable many && value is not string ? many.Cast<object?>() : [value];
            foreach (var groupKey in keys)
            {
                var normalized = CollectionValues.Key(groupKey);
                if (!groups.TryGetValue(normalized, out var group)) groups[normalized] = group = new();
                if (preserveKeys) group.Put(p.Key, p.Value); else group.Push(p.Value);
            }
        }
        return groups;
    }
    public Collection<Collection<T>> GroupBy(string key, bool preserveKeys = false) => GroupBy(v => Functions.DataGet(v, key), preserveKeys);
    public Collection<object?> GroupBy(object[] criteria, bool preserveKeys = false)
    {
        if (criteria.Length == 0) throw new ArgumentException("At least one grouping key is required.", nameof(criteria));
        Func<T, object?> selector = criteria[0] is Func<T, object?> callback ? callback : v => Functions.DataGet(v, (string)criteria[0]);
        return GroupBy(selector, preserveKeys).Map<object?>(g => criteria.Length == 1 ? g : g.GroupBy(criteria[1..], preserveKeys));
    }
    public Collection<R> MapWithKeys<R>(Func<T, object, IEnumerable<KeyValuePair<object, R>>> callback) =>
        New(() => Pairs().SelectMany(p => callback(p.Value, p.Key)));
    public Collection<R> MapWithKeys<R>(Func<T, IDictionary<string, R>> callback) =>
        MapWithKeys((v, _) => callback(v).Select(p => new KeyValuePair<object, R>(p.Key, p.Value)));
    public Collection<object?> MapWithKeys(Func<T, object?> callback) =>
        New(() => this.SelectMany(v => CollectionValues.Pairs(callback(v))));
    public Collection<object?> MapWithKeys(Func<T, object, object?> callback) =>
        New(() => Pairs().SelectMany(p => CollectionValues.Pairs(callback(p.Value, p.Key))));
    public Collection<Collection<object?>> MapToGroups(Func<T, object?> callback) => MapToGroups((v, _) => callback(v));
    public Collection<Collection<object?>> MapToGroups(Func<T, object, object?> callback) => New(() =>
    {
        var groups = new OrderedDictionary<object, Collection<object?>>();
        foreach (var entry in Pairs())
            foreach (var p in CollectionValues.Pairs(callback(entry.Value, entry.Key)).Take(1))
            {
                if (!groups.TryGetValue(p.Key, out var group)) groups[p.Key] = group = new();
                group.Push(p.Value);
            }
        return groups;
    });
    public Collection<R> MapInto<R>() => Map((v, k) =>
    {
        try { return (R)Activator.CreateInstance(typeof(R), [v, k])!; }
        catch (MissingMethodException) { return (R)Activator.CreateInstance(typeof(R), [v])!; }
    });
    public Collection<R> MapSpread<R>(Func<object?[], R> callback) =>
        Map((v, k) => callback(CollectionValues.Pairs(v).Select(p => p.Value).Append(k).ToArray()));
    public Collection<R> MapSpread<A, B, R>(Func<A, B, R> callback) =>
        Map(v => { var values = CollectionValues.Pairs(v).Select(p => p.Value).ToArray(); return callback((A)values[0]!, (B)values[1]!); });
    public Collection<R> FlatMap<R>(Func<T, IEnumerable<R>> callback) => Sequence(() => this.SelectMany(callback));
    public Collection<object?> FlatMap<R>(Func<T, IDictionary<string, R>> callback) => Map(callback).Collapse();
    public Collection<object?> FlatMap(Func<T, object?> callback) => Map(callback).Collapse();
    public Collection<object?> Collapse() => New(() => Collapsed(false));
    public Collection<object?> CollapseWithKeys() => New(() => Collapsed(true));
    IEnumerable<KeyValuePair<object, object?>> Collapsed(bool preserveKeys)
    {
        var index = 0;
        foreach (var v in this)
            if (v is IEnumerable && v is not string)
                foreach (var p in CollectionValues.Pairs(v))
                    yield return new(!preserveKeys && (items is null || CollectionValues.NumericKey(p.Key)) ? index++ : p.Key, p.Value);
    }
    public Collection<object?> Flatten(int depth = int.MaxValue) => Sequence(() => FlattenItems(this, depth));
    static IEnumerable<object?> FlattenItems(IEnumerable values, int depth)
    {
        foreach (var p in CollectionValues.Pairs(values))
        {
            if (depth > 0 && p.Value is IEnumerable nested && p.Value is not string)
                foreach (var child in FlattenItems(nested, depth - 1)) yield return child;
            else yield return p.Value;
        }
    }
    public Collection<object?> Flip() => New(() => Pairs().Select(p => new KeyValuePair<object, object?>(CollectionValues.Key(p.Value), p.Key)));
    public Collection<Dictionary<string, object?>> Select(params string[] keys) =>
        Map(v => keys.Where(k => Functions.DataGet(v, k, Missing) != Missing).ToDictionary(k => k, k => Functions.DataGet(v, k)));
    static readonly object Missing = new();
    public Collection<object?> Dot(int depth = int.MaxValue) => New(() => DotPairs(((IKeyedCollection)this).UntypedPairs(), "", depth));
    static IEnumerable<KeyValuePair<object, object?>> DotPairs(IEnumerable<KeyValuePair<object, object?>> pairs, string prefix, int depth)
    {
        foreach (var p in pairs)
        {
            var key = prefix + CollectionValues.Text(p.Key);
            if (depth > 0 && CollectionValues.IsArray(p.Value) && CollectionValues.Pairs(p.Value).Any())
                foreach (var child in DotPairs(CollectionValues.Pairs(p.Value), key + ".", depth - 1)) yield return child;
            else yield return new(key, p.Value);
        }
    }
    public Collection<object?> Undot() => New(() =>
    {
        var values = new Dictionary<string, object?>();
        foreach (var p in Pairs()) Functions.DataSet(values, CollectionValues.Text(p.Key), p.Value);
        return CollectionValues.Pairs(values);
    });

    public Collection<T> Sort(Comparison<T>? comparison = null) => New(() =>
        Pairs().OrderBy(p => p.Value, Comparer<T>.Create(comparison ?? ((a, b) => CollectionValues.Compare(a, b)))));
    public Collection<T> SortDesc() => Sort((a, b) => CollectionValues.Compare(b, a));
    public Collection<T> SortBy<K>(Func<T, K> key) => New(() => Pairs().OrderBy(p => (object?)key(p.Value), CollectionValues.Comparer));
    public Collection<T> SortBy(string key) => SortBy(v => Functions.DataGet(v, key));
    public Collection<T> SortByDesc<K>(Func<T, K> key) => New(() => Pairs().OrderByDescending(p => (object?)key(p.Value), CollectionValues.Comparer));
    public Collection<T> SortByDesc(string key) => SortByDesc(v => Functions.DataGet(v, key));
    public Collection<T> SortBy(params (string Key, bool Descending)[] comparisons) => Sort((a, b) =>
    {
        foreach (var (key, descending) in comparisons)
        {
            var result = CollectionValues.Compare(Functions.DataGet(a, key), Functions.DataGet(b, key));
            if (result != 0) return descending ? -result : result;
        }
        return 0;
    });
    public Collection<T> SortKeys() => New(() => Pairs().OrderBy(p => p.Key, CollectionValues.Comparer));
    public Collection<T> SortKeysDesc() => New(() => Pairs().OrderByDescending(p => p.Key, CollectionValues.Comparer));
    public Collection<T> SortKeysUsing(Comparison<object> comparison) => New(() => Pairs().OrderBy(p => p.Key, Comparer<object>.Create(comparison)));
    public Collection<T> Shuffle() => Sequence(Shuffled);
    IEnumerable<T> Shuffled()
    {
        var values = this.ToList().ToArray();
        System.Random.Shared.Shuffle(values);
        return values;
    }
    public dynamic? Random()
    {
        var values = this.ToList();
        if (values.Count == 0) throw new ArgumentOutOfRangeException(nameof(values), "Cannot choose from an empty collection.");
        return values[System.Random.Shared.Next(values.Count)];
    }
    public Collection<T> Random(int number, bool preserveKeys = false) => New(() =>
    {
        var values = Pairs().ToArray();
        if (number < 0 || number > values.Length) throw new ArgumentOutOfRangeException(nameof(number));
        var selected = Enumerable.Range(0, values.Length).ToArray();
        System.Random.Shared.Shuffle(selected);
        var picked = selected.Take(number).Order().Select(i => values[i]);
        return preserveKeys ? picked : picked.Select((p, i) => new KeyValuePair<object, T>(i, p.Value));
    });
    public Collection<T> Random(Func<Collection<T>, int> number, bool preserveKeys = false) => New(() =>
    {
        var source = Collect();
        return source.Random(number(source), preserveKeys).Pairs();
    });
    T LastOrFail()
    {
        if (items is { Count: > 0 }) return items.GetAt(items.Count - 1).Value;
        using var iterator = Pairs().GetEnumerator();
        if (!iterator.MoveNext()) throw new ItemNotFoundException();
        var value = iterator.Current.Value;
        while (iterator.MoveNext()) value = iterator.Current.Value;
        return value;
    }
}
