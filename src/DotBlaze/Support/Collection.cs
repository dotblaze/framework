using System.Collections;

namespace DotBlaze.Support;

/// <summary>Fluent wrapper over LINQ, in the style of Laravel's Collection. Other LINQ methods remain usable.</summary>
public class Collection<T>(IEnumerable<T> source) : IEnumerable<T>
{
    readonly List<T> items = [.. source];

    public int Count => items.Count;

    public Collection<T> Where(Func<T, bool> predicate) => new(items.Where(predicate));
    public Collection<TResult> Map<TResult>(Func<T, TResult> selector) => new(items.Select(selector));
    public Collection<TResult> Pluck<TResult>(Func<T, TResult> selector) => Map(selector);
    public Collection<IGrouping<TKey, T>> GroupBy<TKey>(Func<T, TKey> key) => new(items.GroupBy(key));
    public Collection<T> SortBy<TKey>(Func<T, TKey> key) => new(items.OrderBy(key));
    public Collection<T> SortByDesc<TKey>(Func<T, TKey> key) => new(items.OrderByDescending(key));
    public Collection<T> Take(int count) => new(items.Take(count));
    public Collection<Collection<T>> Chunk(int size) => new(items.Chunk(size).Select(c => new Collection<T>(c)));

    // Like Laravel: a duplicate key is overwritten by the last item.
    public Dictionary<TKey, T> KeyBy<TKey>(Func<T, TKey> key) where TKey : notnull
    {
        var result = new Dictionary<TKey, T>();
        foreach (var item in items) result[key(item)] = item;
        return result;
    }

    public T? First() => items.FirstOrDefault();
    public bool IsEmpty() => items.Count == 0;

    public IEnumerator<T> GetEnumerator() => items.GetEnumerator();
    IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
}

/// <summary>Global functions; enable with <c>using static DotBlaze.Support.Functions;</c>.</summary>
public static class Functions
{
    public static Collection<T> Collect<T>(IEnumerable<T> items) => new(items);

    /// <summary>Translate, like Laravel's <c>__()</c>: <c>__("Welcome back!")</c>, <c>__("messages.welcome", new { name })</c>. See <see cref="Lang"/>.</summary>
    public static string __(string key, object? replace = null) => Lang.Get(key, replace);

    /// <summary>Translate with a plural form for <paramref name="count"/>, like Laravel's <c>trans_choice()</c>.</summary>
    public static string TransChoice(string key, long count, object? replace = null) => Lang.Choice(key, count, replace);
}
