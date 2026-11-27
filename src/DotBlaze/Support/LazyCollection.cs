using System.Diagnostics;
using System.Runtime.ExceptionServices;
using System.Text.Json.Serialization;

namespace DotBlaze.Support;

/// <summary>Replayable keyed sequence. The factory is called only when enumerating, once per enumeration.</summary>
[JsonConverter(typeof(CollectionJsonConverter))]
public sealed class LazyCollection<T> : Collection<T>, IDisposable
{
    readonly Func<IEnumerable<KeyValuePair<object, T>>> source;
    readonly Action? dispose;
    bool disposed;

    public LazyCollection(Func<IEnumerable<T>> source) : this(() => source().Select((value, key) => new KeyValuePair<object, T>(key, value)), null)
    {
        ArgumentNullException.ThrowIfNull(source);
    }
    public LazyCollection(IEnumerable<T> source) : this(() => Source(source), null)
    {
        ArgumentNullException.ThrowIfNull(source);
    }
    LazyCollection(Func<IEnumerable<KeyValuePair<object, T>>> source, Action? dispose) : base(true)
    {
        this.source = source;
        this.dispose = dispose;
    }
    static IEnumerable<KeyValuePair<object, T>> Source(IEnumerable<T> source) =>
        source is Collection<T> collection ? collection.Pairs() : source.Select((v, i) => new KeyValuePair<object, T>(i, v));
    public static LazyCollection<T> FromPairs(Func<IEnumerable<KeyValuePair<object, T>>> source) => new(source, null);
    internal static LazyCollection<T> FromPairs(Func<IEnumerable<KeyValuePair<object, T>>> source, Action dispose) => new(source, dispose);
    public override IEnumerable<KeyValuePair<object, T>> Pairs()
    {
        ObjectDisposedException.ThrowIf(disposed, this);
        return source();
    }
    protected override Collection<R> New<R>(Func<IEnumerable<KeyValuePair<object, R>>> source) => LazyCollection<R>.FromPairs(source, Dispose);
    public void Dispose()
    {
        if (disposed) return;
        disposed = true;
        dispose?.Invoke();
    }
}

public static class LazyCollection
{
    public static LazyCollection<T> Make<T>(Func<IEnumerable<T>> source) => new(source);
    public static LazyCollection<T> Make<T>(IEnumerable<T> source) => new(source);
    public static LazyCollection<T> Make<K, T>(IDictionary<K, T> source) where K : notnull =>
        LazyCollection<T>.FromPairs(() => source.Select(p => new KeyValuePair<object, T>(CollectionValues.Key(p.Key), p.Value)));
    public static LazyCollection<object?> Make(object? source = null) => LazyCollection<object?>.FromPairs(() => CollectionValues.Pairs(source));
    public static LazyCollection<object?> FromJson(string json) => new(() => Collection.FromJson(json));
    public static LazyCollection<int> Range(int from, int to, int step = 1)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(step, 1);
        return new(() => Values());
        IEnumerable<int> Values()
        {
            var increment = from <= to ? (long)step : -step;
            for (long value = from; increment > 0 ? value <= to : value >= to; value += increment) yield return (int)value;
        }
    }
    public static LazyCollection<long> Times(long? count = null) => new(() => Values(count));
    static IEnumerable<long> Values(long? count)
    {
        for (long value = 1; count is null || value <= count; value++) yield return value;
    }
    public static LazyCollection<T> Times<T>(Func<long, T> callback, long? count = null) => new(() => Values(count).Select(callback));
}

public partial class Collection<T>
{
    public LazyCollection<T> Eager() => new(Collect());
    public LazyCollection<T> TapEach(Action<T> callback) => TapEach((v, _) => callback(v));
    public LazyCollection<T> TapEach(Action<T, object> callback) => LazyCollection<T>.FromPairs(() => Iterate(callback));
    IEnumerable<KeyValuePair<object, T>> Iterate(Action<T, object> callback)
    {
        foreach (var p in Pairs()) { callback(p.Value, p.Key); yield return p; }
    }
    public LazyCollection<T> TakeUntilTimeout(DateTimeOffset timeout, Action<object?, object?>? callback = null) =>
        LazyCollection<T>.FromPairs(() => Until(timeout, callback));
    IEnumerable<KeyValuePair<object, T>> Until(DateTimeOffset timeout, Action<object?, object?>? callback)
    {
        if (Date.UtcNow >= timeout) { callback?.Invoke(null, null); yield break; }
        foreach (var p in Pairs())
        {
            yield return p;
            if (Date.UtcNow < timeout) continue;
            callback?.Invoke(p.Value, p.Key);
            yield break;
        }
    }
    public LazyCollection<T> Throttle(double seconds)
    {
        if (!double.IsFinite(seconds) || seconds < 0) throw new ArgumentOutOfRangeException(nameof(seconds));
        return LazyCollection<T>.FromPairs(Throttled);
        IEnumerable<KeyValuePair<object, T>> Throttled()
        {
            foreach (var p in Pairs())
            {
                var start = Stopwatch.GetTimestamp();
                yield return p;
                var remaining = TimeSpan.FromSeconds(seconds) - Stopwatch.GetElapsedTime(start);
                if (remaining > TimeSpan.Zero) Thread.Sleep(remaining);
            }
        }
    }
    public LazyCollection<T> WithHeartbeat(TimeSpan interval, Action callback)
    {
        if (interval <= TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(interval));
        return LazyCollection<T>.FromPairs(Heartbeat);
        IEnumerable<KeyValuePair<object, T>> Heartbeat()
        {
            var next = Date.UtcNow + interval;
            foreach (var p in Pairs())
            {
                if (Date.UtcNow >= next) { callback(); next = Date.UtcNow + interval; }
                yield return p;
            }
        }
    }
    public LazyCollection<T> Remember()
    {
        var cache = new RememberedPairs<T>(() => Pairs().GetEnumerator());
        return LazyCollection<T>.FromPairs(cache.Read, cache.Dispose);
    }
}

// Remember deliberately retains a partially consumed iterator. Dispose the returned collection to close it early.
internal sealed class RememberedPairs<T>(Func<IEnumerator<KeyValuePair<object, T>>> source) : IDisposable
{
    readonly object gate = new();
    readonly List<KeyValuePair<object, T>> cache = [];
    IEnumerator<KeyValuePair<object, T>>? iterator;
    ExceptionDispatchInfo? failure;
    bool completed, disposed;

    internal IEnumerable<KeyValuePair<object, T>> Read()
    {
        for (var index = 0; ; index++)
        {
            KeyValuePair<object, T> item;
            lock (gate)
            {
                ObjectDisposedException.ThrowIf(disposed, this);
                if (index < cache.Count) item = cache[index];
                else
                {
                    failure?.Throw();
                    if (completed) yield break;
                    try
                    {
                        iterator ??= source();
                        if (!iterator.MoveNext())
                        {
                            completed = true;
                            iterator.Dispose();
                            iterator = null;
                            yield break;
                        }
                        item = iterator.Current;
                        cache.Add(item);
                    }
                    catch (Exception e)
                    {
                        failure = ExceptionDispatchInfo.Capture(e);
                        iterator?.Dispose();
                        iterator = null;
                        throw;
                    }
                }
            }
            yield return item;
        }
    }
    public void Dispose()
    {
        lock (gate)
        {
            if (disposed) return;
            disposed = true;
            iterator?.Dispose();
            iterator = null;
            cache.Clear();
        }
    }
}
