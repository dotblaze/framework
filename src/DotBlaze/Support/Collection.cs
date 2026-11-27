namespace DotBlaze.Support;

/// <summary>Global functions; enable with <c>using static DotBlaze.Support.Functions;</c>.</summary>
public static partial class Functions
{
    public static Collection<T> Collect<T>(IEnumerable<T> items) => new(items);
    public static Collection<T> Collect<TKey, T>(IDictionary<TKey, T> items) where TKey : notnull =>
        Collection<T>.FromPairs(items.Select(p => new KeyValuePair<object, T>(p.Key, p.Value)));
    public static Collection<object?> Collect() => new();
    public static Collection<object?> Collect(object? items) => Collection.Make(items);

    /// <summary>Translate, like Laravel's <c>__()</c>: <c>__("Welcome back!")</c>, <c>__("messages.welcome", new { name })</c>. See <see cref="Lang"/>.</summary>
    public static string __(string key, object? replace = null) => Lang.Get(key, replace);

    /// <summary>Translate with a plural form for <paramref name="count"/>, like Laravel's <c>trans_choice()</c>.</summary>
    public static string TransChoice(string key, long count, object? replace = null) => Lang.Choice(key, count, replace);

    /// <summary>Stop the request with an HTTP error, like Laravel's <c>abort(404)</c>: throws an <see cref="HttpException"/>.</summary>
    [System.Diagnostics.CodeAnalysis.DoesNotReturn]
    public static void Abort(int status, string? message = null, IDictionary<string, string>? headers = null) =>
        throw new HttpException(status, message, headers);

    /// <summary><see cref="Abort"/> when <paramref name="condition"/> is true, like Laravel's <c>abort_if</c>.</summary>
    public static void AbortIf([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(true)] bool condition, int status, string? message = null,
        IDictionary<string, string>? headers = null)
    {
        if (condition) throw new HttpException(status, message, headers);
    }

    /// <summary><see cref="Abort"/> unless <paramref name="condition"/> is true, like Laravel's <c>abort_unless</c>.</summary>
    public static void AbortUnless([System.Diagnostics.CodeAnalysis.DoesNotReturnIf(false)] bool condition, int status, string? message = null,
        IDictionary<string, string>? headers = null)
    {
        if (!condition) throw new HttpException(status, message, headers);
    }

    /// <summary>Report (log) an exception and carry on, like Laravel's <c>report($e)</c>. See <see cref="Exceptions"/>.</summary>
    public static Task Report(Exception exception) => Exceptions.Report(exception);

    /// <summary>Run <paramref name="callback"/>; if it throws, report the exception and return <paramref name="fallback"/> (Laravel's <c>rescue</c>).</summary>
    public static T Rescue<T>(Func<T> callback, T fallback = default!, bool report = true)
    {
        try { return callback(); }
        catch (Exception e)
        {
            if (report) _ = Exceptions.Report(e);
            return fallback;
        }
    }

    /// <inheritdoc cref="Rescue{T}(Func{T}, T, bool)"/>
    public static async Task<T> Rescue<T>(Func<Task<T>> callback, T fallback = default!, bool report = true)
    {
        try { return await callback(); }
        catch (Exception e)
        {
            if (report) await Exceptions.Report(e);
            return fallback;
        }
    }
}
