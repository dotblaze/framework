using System.Collections;

namespace DotBlaze.Support;

public partial class Collection<T>
{
    static IEnumerable<KeyValuePair<object, T>> SourcePairs(IEnumerable<T> source) =>
        source is Collection<T> c ? c.Pairs() : source.Select((v, i) => new KeyValuePair<object, T>(i, v));
    public Collection<T> Only(params object[]? keys)
    {
        if (keys is null) return New(() => Pairs());
        var wanted = CollectionValues.KeyList(keys).Select(CollectionValues.Key).ToHashSet();
        return New(Selected);
        IEnumerable<KeyValuePair<object, T>> Selected()
        {
            var remaining = new HashSet<object>(wanted);
            if (remaining.Count == 0) yield break;
            foreach (var p in Pairs())
            {
                if (!remaining.Remove(p.Key)) continue;
                yield return p;
                if (remaining.Count == 0) yield break;
            }
        }
    }
    public Collection<T> Except(params object[]? keys)
    {
        if (keys is null) return New(() => Pairs());
        var unwanted = CollectionValues.KeyList(keys).Select(CollectionValues.Key).ToHashSet();
        return New(() => Pairs().Where(p => !unwanted.Contains(p.Key)));
    }
    public Collection<T> Concat(IEnumerable<T> source) => New(() => Concatenated(source));
    IEnumerable<KeyValuePair<object, T>> Concatenated(IEnumerable<T> source)
    {
        long index = 0;
        foreach (var p in Pairs())
        {
            yield return items is null ? new(CollectionValues.Key(index++), p.Value) : p;
            if (items is null) continue;
            if (CollectionValues.NumericKey(p.Key)) index = Math.Max(index, checked(Convert.ToInt64(p.Key) + 1));
        }
        foreach (var v in source) yield return new(CollectionValues.Key(index++), v);
    }
    public Collection<T> Merge(IEnumerable<T> source) => New(() => MergePairs(SourcePairs(source)));
    public Collection<T> Merge<K>(IDictionary<K, T> source) where K : notnull =>
        New(() => MergePairs(source.Select(p => new KeyValuePair<object, T>(CollectionValues.Key(p.Key), p.Value))));
    IEnumerable<KeyValuePair<object, T>> MergePairs(IEnumerable<KeyValuePair<object, T>> source)
    {
        var result = new Collection<T>();
        foreach (var p in Pairs().Concat(source))
            if (CollectionValues.NumericKey(p.Key)) result.Push(p.Value); else result.Put(p.Key, p.Value);
        return result.Pairs();
    }
    public Collection<T> Union(IEnumerable<T> source) => New(() => UnionPairs(SourcePairs(source)));
    public Collection<T> Union<K>(IDictionary<K, T> source) where K : notnull =>
        New(() => UnionPairs(source.Select(p => new KeyValuePair<object, T>(CollectionValues.Key(p.Key), p.Value))));
    IEnumerable<KeyValuePair<object, T>> UnionPairs(IEnumerable<KeyValuePair<object, T>> source)
    {
        var result = Collect();
        foreach (var p in source) if (!result.Has(p.Key)) result.Put(p.Key, p.Value);
        return result.Pairs();
    }
    public Collection<T> Replace(IEnumerable<T> source) => New(() => ReplacePairs(SourcePairs(source)));
    public Collection<T> Replace<K>(IDictionary<K, T> source) where K : notnull =>
        New(() => ReplacePairs(source.Select(p => new KeyValuePair<object, T>(CollectionValues.Key(p.Key), p.Value))));
    IEnumerable<KeyValuePair<object, T>> ReplacePairs(IEnumerable<KeyValuePair<object, T>> source)
    {
        var replacements = FromPairs(source).items!;
        foreach (var p in Pairs())
        {
            if (replacements.Remove(p.Key, out var replacement)) yield return new(p.Key, replacement);
            else yield return p;
        }
        foreach (var p in replacements) yield return p;
    }
    public Collection<object?> MergeRecursive(object source) => New(() => RecursiveMerge(this, source, false).Pairs());
    public Collection<object?> ReplaceRecursive(object source) => New(() => RecursiveMerge(this, source, true).Pairs());
    static Collection<object?> RecursiveMerge(object? left, object? right, bool replace)
    {
        var result = Collection.Make(left);
        if (!replace) result = result.ReindexNumericKeys();
        foreach (var p in CollectionValues.Pairs(right))
        {
            if (!replace && CollectionValues.NumericKey(p.Key)) { result.Push(p.Value); continue; }
            if (result.Has(p.Key))
            {
                object? existing = result.Get(p.Key);
                if (replace)
                    result.Put(p.Key, CollectionValues.IsArray(existing) && CollectionValues.IsArray(p.Value)
                        ? RecursiveMerge(existing, p.Value, true) : p.Value);
                else
                    result.Put(p.Key, RecursiveMerge(CollectionValues.IsArray(existing) ? existing : new[] { existing },
                        CollectionValues.IsArray(p.Value) ? p.Value : new[] { p.Value }, false));
            }
            else result.Put(p.Key, p.Value);
        }
        return result;
    }
    public Collection<R> Combine<R>(IEnumerable<R> values) => New(() => Combined(values));
    IEnumerable<KeyValuePair<object, R>> Combined<R>(IEnumerable<R> values)
    {
        using var keys = GetEnumerator();
        using var data = values.GetEnumerator();
        while (keys.MoveNext())
        {
            if (!data.MoveNext()) throw new ArgumentException("Keys and values must contain the same number of items.", nameof(values));
            yield return new(CollectionValues.Key(keys.Current), data.Current);
        }
        if (data.MoveNext()) throw new ArgumentException("Keys and values must contain the same number of items.", nameof(values));
    }
    public Collection<T> Diff(IEnumerable<T> source) => DiffUsing(source, (a, b) => StringComparer.Ordinal.Compare(CollectionValues.Text(a), CollectionValues.Text(b)));
    public Collection<T> DiffUsing(IEnumerable<T> source, Comparison<T> comparison) => New(() =>
    {
        var others = source.ToList();
        return Pairs().Where(p => !others.Any(v => comparison(p.Value, v) == 0));
    });
    public Collection<T> DiffAssoc(Collection<T> source) => DiffAssocUsing(source, (a, b) => StringComparer.Ordinal.Compare(CollectionValues.Text(a), CollectionValues.Text(b)));
    public Collection<T> DiffAssocUsing(Collection<T> source, Comparison<object> keyComparison) => New(() =>
    {
        var others = source.Pairs().ToArray();
        return Pairs().Where(p => !others.Any(v => keyComparison(p.Key, v.Key) == 0 && CollectionValues.Text(p.Value) == CollectionValues.Text(v.Value)));
    });
    public Collection<T> DiffKeys(Collection<T> source) => DiffKeysUsing(source, (a, b) => StringComparer.Ordinal.Compare(CollectionValues.Text(a), CollectionValues.Text(b)));
    public Collection<T> DiffKeysUsing(Collection<T> source, Comparison<object> comparison) => New(() =>
    {
        var keys = source.Pairs().Select(p => p.Key).ToArray();
        return Pairs().Where(p => !keys.Any(k => comparison(p.Key, k) == 0));
    });
    public Collection<T> Intersect(IEnumerable<T> source) => IntersectUsing(source, (a, b) => StringComparer.Ordinal.Compare(CollectionValues.Text(a), CollectionValues.Text(b)));
    public Collection<T> IntersectUsing(IEnumerable<T> source, Comparison<T> comparison) => New(() =>
    {
        var others = source.ToList();
        return Pairs().Where(p => others.Any(v => comparison(p.Value, v) == 0));
    });
    public Collection<T> IntersectAssoc(Collection<T> source) => IntersectAssocUsing(source, (a, b) => StringComparer.Ordinal.Compare(CollectionValues.Text(a), CollectionValues.Text(b)));
    public Collection<T> IntersectAssocUsing(Collection<T> source, Comparison<object> comparison) => New(() =>
    {
        var others = source.Pairs().ToArray();
        return Pairs().Where(p => others.Any(v => comparison(p.Key, v.Key) == 0 && CollectionValues.Text(p.Value) == CollectionValues.Text(v.Value)));
    });
    public Collection<T> IntersectByKeys(Collection<T> source) => New(() =>
    {
        var keys = source.Pairs().Select(p => p.Key).ToHashSet();
        return Pairs().Where(p => keys.Contains(p.Key));
    });
    public Collection<T> Unique(Func<T, object?>? selector = null, bool strict = false) => New(() => UniquePairs(selector, strict));
    IEnumerable<KeyValuePair<object, T>> UniquePairs(Func<T, object?>? selector, bool strict)
    {
        var seen = new List<object?>();
        foreach (var p in Pairs())
        {
            var value = selector is null ? p.Value : selector(p.Value);
            if (seen.Any(v => CollectionValues.Equal(v, value, strict))) continue;
            seen.Add(value);
            yield return p;
        }
    }
    public Collection<T> Unique(string key, bool strict = false) => Unique(v => Functions.DataGet(v, key), strict);
    public Collection<T> UniqueStrict(Func<T, object?>? selector = null) => Unique(selector, true);
    public Collection<T> UniqueStrict(string key) => Unique(key, true);
    public Collection<object?> Duplicates(Func<T, object?>? selector = null, bool strict = false) => New(() => DuplicatePairs(selector, strict));
    IEnumerable<KeyValuePair<object, object?>> DuplicatePairs(Func<T, object?>? selector, bool strict)
    {
        var seen = new List<object?>();
        foreach (var p in Pairs())
        {
            var value = selector is null ? p.Value : selector(p.Value);
            if (seen.Any(v => CollectionValues.Equal(v, value, strict))) yield return new(p.Key, value);
            else seen.Add(value);
        }
    }
    public Collection<object?> Duplicates(string key, bool strict = false) => Duplicates(v => Functions.DataGet(v, key), strict);
    public Collection<object?> DuplicatesStrict(Func<T, object?>? selector = null) => Duplicates(selector, true);
    public Collection<object?> DuplicatesStrict(string key) => Duplicates(key, true);
    public Collection<Collection<T>> Partition(Func<T, bool> callback) => Partition((v, _) => callback(v));
    public Collection<Collection<T>> Partition(Func<T, object, bool> callback) => Sequence(() =>
    {
        var yes = new Collection<T>();
        var no = new Collection<T>();
        foreach (var p in Pairs()) (callback(p.Value, p.Key) ? yes : no).Put(p.Key, p.Value);
        return new[] { yes, no };
    });
    public Collection<Collection<T>> Partition(string key, object? value) => Partition(v => CollectionValues.Equal(Functions.DataGet(v, key), value));
    public Collection<Collection<T>> Partition(string key) => Partition(v => CollectionValues.Truth(Functions.DataGet(v, key)));
    public Collection<Collection<T>> Partition(string key, string op, object? value) => Partition(v => CollectionValues.Test(Functions.DataGet(v, key), op, value));
    public Collection<Collection<object?>> CrossJoin(params IEnumerable[] lists) => Sequence(() =>
    {
        IEnumerable<object?[]> rows = this.Select(v => new object?[] { v });
        foreach (var list in lists)
        {
            var right = CollectionValues.Pairs(list).Select(p => p.Value).ToArray();
            rows = rows.SelectMany(row => right.Select(v => row.Append(v).ToArray()));
        }
        return rows.Select(row => new Collection<object?>(row));
    });
    public Collection<Collection<object?>> CrossJoin<R>(R[] list) => CrossJoin((IEnumerable)list);
    public Collection<Collection<object?>> Zip(params IEnumerable[] lists) => Sequence(() => Rows(lists));
    public Collection<Collection<object?>> Zip<R>(R[] list) => Zip((IEnumerable)list);
    IEnumerable<Collection<object?>> Rows(IEnumerable[] lists)
    {
        var iterators = new List<IEnumerator>();
        try
        {
            iterators.Add(GetEnumerator());
            foreach (var list in lists) iterators.Add(list.GetEnumerator());
            while (true)
            {
                var moved = iterators.Select(i => i.MoveNext()).ToArray();
                if (!moved.Any(v => v)) yield break;
                yield return new Collection<object?>(iterators.Select((i, n) => moved[n] ? i.Current : null));
            }
        }
        finally { foreach (var iterator in iterators) (iterator as IDisposable)?.Dispose(); }
    }
}
