namespace DotBlaze.Support;

public partial class Collection<T>
{
    public decimal Sum(Func<T, object?>? selector = null) => this.Aggregate(0m, (sum, v) => sum + CollectionValues.Number(selector is null ? v : selector(v)));
    public decimal Sum(string key) => Sum(v => Functions.DataGet(v, key));
    public decimal? Avg(Func<T, object?>? selector = null)
    {
        decimal total = 0;
        var count = 0;
        foreach (var v in this)
        {
            var value = selector is null ? v : selector(v);
            if (value is null) continue;
            total += CollectionValues.Number(value);
            count++;
        }
        return count == 0 ? null : total / count;
    }
    public decimal? Avg(string key) => Avg(v => Functions.DataGet(v, key));
    public decimal? Average(Func<T, object?>? selector = null) => Avg(selector);
    public decimal? Average(string key) => Avg(key);
    public dynamic? Min(Func<T, object?>? selector = null) => Extreme(selector, false);
    public dynamic? Min(string key) => Min(v => Functions.DataGet(v, key));
    public dynamic? Max(Func<T, object?>? selector = null) => Extreme(selector, true);
    public dynamic? Max(string key) => Max(v => Functions.DataGet(v, key));
    object? Extreme(Func<T, object?>? selector, bool max)
    {
        object? result = null;
        foreach (var v in this)
        {
            var value = selector is null ? v : selector(v);
            if (value is not null && (result is null || (max ? CollectionValues.Compare(value, result) > 0 : CollectionValues.Compare(value, result) < 0)))
                result = value;
        }
        return result;
    }
    public decimal? Median(Func<T, object?>? selector = null)
    {
        var values = this.Select(v => selector is null ? (object?)v : selector(v)).Where(v => v is not null).Select(CollectionValues.Number).Order().ToArray();
        if (values.Length == 0) return null;
        var middle = values.Length / 2;
        return values.Length % 2 == 0 ? (values[middle - 1] + values[middle]) / 2 : values[middle];
    }
    public decimal? Median(string key) => Median(v => Functions.DataGet(v, key));
    public Collection<int> CountBy(Func<T, object?>? selector = null) => New(() =>
    {
        var counts = new OrderedDictionary<object, int>();
        foreach (var value in this)
        {
            var key = CollectionValues.Key(selector is null ? value : selector(value));
            counts[key] = counts.TryGetValue(key, out var count) ? count + 1 : 1;
        }
        return counts;
    });
    public Collection<int> CountBy(string key) => CountBy(v => Functions.DataGet(v, key));
    public object[]? Mode(Func<T, object?>? selector = null)
    {
        var counts = CountBy(selector).Collect();
        if (counts.IsEmpty()) return null;
        var max = counts.Max();
        return counts.Filter(v => v == (int)max).Keys().ToList().ToArray();
    }
    public object[]? Mode(string key) => Mode(v => Functions.DataGet(v, key));
    public decimal? Percentage(Func<T, bool> callback, int precision = 2)
    {
        var total = 0;
        var matched = 0;
        foreach (var value in this) { total++; if (callback(value)) matched++; }
        return total == 0 ? null : Math.Round((decimal)matched / total * 100, precision, MidpointRounding.AwayFromZero);
    }
    public string Implode(string glue) => string.Join(glue, this.Select(v => CollectionValues.Text(v)));
    public string Implode(string key, string glue) => string.Join(glue, this.Select(v => CollectionValues.Text(Functions.DataGet(v, key))));
    public string Implode(Func<T, object?> callback, string glue = "") => string.Join(glue, this.Select(v => CollectionValues.Text(callback(v))));
    public string Join(string glue, string finalGlue = "")
    {
        var values = this.Select(v => CollectionValues.Text(v)).ToArray();
        if (values.Length < 2 || finalGlue.Length == 0) return string.Join(glue, values);
        return string.Join(glue, values[..^1]) + finalGlue + values[^1];
    }
    public Collection<T> Each(Action<T> callback) => Each((v, _) => { callback(v); return true; });
    public Collection<T> Each(Action<T, object> callback) => Each((v, k) => { callback(v, k); return true; });
    public Collection<T> Each(Func<T, bool> callback) => Each((v, _) => callback(v));
    public Collection<T> Each(Func<T, object, bool> callback)
    {
        foreach (var p in Pairs()) if (!callback(p.Value, p.Key)) break;
        return this;
    }
    public Collection<T> EachSpread(Func<object?[], bool> callback) =>
        Each((v, k) => callback(CollectionValues.Pairs(v).Select(p => p.Value).Append(k).ToArray()));
    public Collection<T> EachSpread<A, B>(Func<A, B, bool> callback) =>
        Each(v => { var args = CollectionValues.Pairs(v).Select(p => p.Value).ToArray(); return callback((A)args[0]!, (B)args[1]!); });
    public Collection<T> Tap(Action<Collection<T>> callback) { callback(this); return this; }
    public R Pipe<R>(Func<Collection<T>, R> callback) => callback(this);
    public R PipeInto<R>() => (R)Activator.CreateInstance(typeof(R), [this])!;
    public object? PipeThrough(params Func<object?, object?>[] callbacks) => callbacks.Aggregate((object?)this, (value, callback) => callback(value));
    public R Reduce<R>(Func<R, T, R> callback, R initial = default!) => Reduce((value, item, _) => callback(value, item), initial);
    public object? Reduce(Func<object?, T, object?> callback) => Reduce((value, item, _) => callback(value, item), (object?)null);
    public R Reduce<R>(Func<R, T, object, R> callback, R initial = default!)
    {
        foreach (var p in Pairs()) initial = callback(initial, p.Value, p.Key);
        return initial;
    }
    public R ReduceInto<R>(R initial, Action<R, T> callback) => ReduceInto(initial, (value, item, _) => callback(value, item));
    public R ReduceInto<R>(R initial, Action<R, T, object> callback)
    {
        foreach (var p in Pairs()) callback(initial, p.Value, p.Key);
        return initial;
    }
    public R ReduceInto<R>(R initial, CollectionAccumulator<R, T> callback)
    {
        foreach (var p in Pairs()) callback(ref initial, p.Value, p.Key);
        return initial;
    }
    public object?[] ReduceSpread(Func<object?[], T, object, object?[]> callback, params object?[] initial)
    {
        foreach (var p in Pairs()) initial = callback(initial, p.Value, p.Key) ?? throw new InvalidOperationException("ReduceSpread must return an array.");
        return initial;
    }
    public Collection<T> When(bool condition, Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) =>
        (condition ? callback(this) : fallback?.Invoke(this)) ?? this;
    public Collection<T> When(Func<Collection<T>, bool> condition, Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) =>
        When(condition(this), callback, fallback);
    public dynamic? When<R>(bool condition, Func<Collection<T>, R> callback, Func<Collection<T>, R>? fallback = null) =>
        (condition ? callback(this) : fallback is null ? (object?)this : fallback(this)) ?? this;
    public Collection<T> Unless(bool condition, Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) => When(!condition, callback, fallback);
    public dynamic? Unless<R>(bool condition, Func<Collection<T>, R> callback, Func<Collection<T>, R>? fallback = null) => When(!condition, callback, fallback);
    public Collection<T> WhenEmpty(Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) => When(IsEmpty(), callback, fallback);
    public Collection<T> WhenNotEmpty(Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) => When(IsNotEmpty(), callback, fallback);
    public Collection<T> UnlessEmpty(Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) => WhenNotEmpty(callback, fallback);
    public Collection<T> UnlessNotEmpty(Func<Collection<T>, Collection<T>?> callback, Func<Collection<T>, Collection<T>?>? fallback = null) => WhenEmpty(callback, fallback);
    public Collection<T> Dump(TextWriter? output = null) { (output ?? Console.Out).WriteLine(ToPrettyJson()); return this; }
    public void Dd(TextWriter? output = null) { Dump(output); throw new CollectionDumpException(); }

    void Mutable()
    {
        if (items is null) throw new NotSupportedException("Lazy collections cannot be mutated. Call Collect() first.");
    }
    public Collection<T> Put(object key, T value)
    {
        Mutable();
        key = CollectionValues.Key(key);
        items![key] = value;
        if (CollectionValues.NumericKey(key)) nextIndex = Math.Max(nextIndex, checked(Convert.ToInt64(key) + 1));
        return this;
    }
    public dynamic? GetOrPut(object key, Func<T> value)
    {
        Mutable();
        if (Has(key)) return Get(key);
        var result = value();
        Put(key, result);
        return result;
    }
    public Collection<T> Push(params T[] values)
    {
        Mutable();
        foreach (var value in values) Put(CollectionValues.Key(nextIndex), value);
        return this;
    }
    public Collection<T> Forget(params object[] keys)
    {
        Mutable();
        foreach (var key in CollectionValues.KeyList(keys)) items!.Remove(CollectionValues.Key(key));
        return this;
    }
    public dynamic? Pull(object key, object? fallback = null)
    {
        Mutable();
        object? value = Get(key, fallback);
        Forget(key);
        return value;
    }
    public Collection<T> Transform(Func<T, T> callback) => Transform((v, _) => callback(v));
    public Collection<T> Transform(Func<T, object, T> callback)
    {
        Mutable();
        var transformed = Map(callback).Pairs().ToArray();
        foreach (var p in transformed) items![p.Key] = p.Value;
        return this;
    }
    public Collection<T> Prepend(T value)
    {
        Mutable();
        Assign(new Collection<T>(new[] { value }).Merge(this));
        return this;
    }
    public Collection<T> Prepend(T value, object key)
    {
        Mutable();
        var result = new Collection<T>().Put(key, value);
        foreach (var p in Pairs()) if (!result.Has(p.Key)) result.Put(p.Key, p.Value);
        Assign(result);
        return this;
    }
    public dynamic? Pop(int count = 1)
    {
        Mutable();
        if (count < 1) return new Collection<T>();
        if (count == 1)
        {
            if (items!.Count == 0) return null;
            var last = items.GetAt(items.Count - 1);
            items.RemoveAt(items.Count - 1);
            if (CollectionValues.NumericKey(last.Key) && Convert.ToInt64(last.Key) == nextIndex - 1) nextIndex--;
            return last.Value;
        }
        var values = new Collection<T>();
        for (var i = 0; i < count && items!.Count > 0; i++) values.Push((T)Pop()!);
        return values;
    }
    public dynamic? Shift(int count = 1)
    {
        Mutable();
        ArgumentOutOfRangeException.ThrowIfNegative(count);
        if (count == 0) return new Collection<T>();
        if (count == 1)
        {
            if (items!.Count == 0) return null;
            var first = items.GetAt(0).Value;
            items.RemoveAt(0);
            Assign(ReindexNumericKeys());
            return first;
        }
        var values = new Collection<T>();
        for (var i = 0; i < count && items!.Count > 0; i++) values.Push((T)Shift()!);
        return values;
    }
    public Collection<T> Splice(int offset, int? length = null, IEnumerable<T>? replacement = null)
    {
        Mutable();
        var start = offset < 0 ? Math.Max(0, Count + offset) : Math.Min(offset, Count);
        var size = length is null ? Count - start : length < 0 ? Math.Max(0, Count - start + length.Value) : Math.Min(length.Value, Count - start);
        var removed = Slice(start, size).ReindexNumericKeys();
        var result = FromPairs(Pairs().Take(start)).Merge(replacement ?? []).Merge(FromPairs(Pairs().Skip(start + size)));
        Assign(result);
        return removed;
    }
    internal Collection<T> ReindexNumericKeys()
    {
        var result = new Collection<T>();
        foreach (var p in Pairs()) if (CollectionValues.NumericKey(p.Key)) result.Push(p.Value); else result.Put(p.Key, p.Value);
        return result;
    }
    void Assign(Collection<T> source)
    {
        items = new(source.Pairs());
        nextIndex = source.nextIndex;
    }
}

/// <summary>Dd aborts the current operation without terminating the web server process.</summary>
public sealed class CollectionDumpException() : Exception("Collection execution stopped by Dd.");

public delegate void CollectionAccumulator<R, in T>(ref R accumulator, T value, object key);
