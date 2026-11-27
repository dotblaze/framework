using System.Collections;
using System.Collections.Concurrent;

namespace DotBlaze.Support;

public static partial class Functions
{
    public static T Tap<T>(T value, Action<T> callback)
    {
        callback(value);
        return value;
    }

    public static bool Blank(object? value)
    {
        if (value is null) return true;
        if (value is string text) return string.IsNullOrWhiteSpace(text);
        if (value is ICollection collection) return collection.Count == 0;
        if (value is not IEnumerable items) return false;
        var iterator = items.GetEnumerator();
        try { return !iterator.MoveNext(); }
        finally { (iterator as IDisposable)?.Dispose(); }
    }

    public static bool Filled(object? value) => !Blank(value);

    /// <summary>Cache a result (or Task) per key and result type in the current request/job/command scope.</summary>
    public static T Once<T>(string key, Func<T> callback)
    {
        ArgumentException.ThrowIfNullOrEmpty(key);
        ArgumentNullException.ThrowIfNull(callback);
        return ServiceScope.Current.GetRequiredService<OnceCache>().Get(key, callback);
    }

    public static T Retry<T>(int times, Func<T> callback, int sleepMilliseconds = 0, Func<Exception, bool>? when = null)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(times);
        ArgumentOutOfRangeException.ThrowIfNegative(sleepMilliseconds);
        ArgumentNullException.ThrowIfNull(callback);
        for (var attempt = 1; ; attempt++)
        {
            try { return callback(); }
            catch (Exception e) when (e is not OperationCanceledException && attempt < times && (when?.Invoke(e) ?? true))
            {
                if (sleepMilliseconds > 0) Thread.Sleep(sleepMilliseconds);
            }
        }
    }

    // Prefer awaiting a Task-returning callback over inferring T = Task in the synchronous overload.
    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static async Task<T> Retry<T>(int times, Func<Task<T>> callback, int sleepMilliseconds = 0,
        Func<Exception, bool>? when = null, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfNegativeOrZero(times);
        ArgumentOutOfRangeException.ThrowIfNegative(sleepMilliseconds);
        ArgumentNullException.ThrowIfNull(callback);
        for (var attempt = 1; ; attempt++)
        {
            cancellationToken.ThrowIfCancellationRequested();
            try { return await callback(); }
            catch (Exception e) when (e is not OperationCanceledException && attempt < times && (when?.Invoke(e) ?? true))
            {
                await Task.Delay(sleepMilliseconds, cancellationToken);
            }
        }
    }

    public static void Retry(int times, Action callback, int sleepMilliseconds = 0, Func<Exception, bool>? when = null)
    {
        ArgumentNullException.ThrowIfNull(callback);
        Retry(times, () => { callback(); return true; }, sleepMilliseconds, when);
    }

    [System.Runtime.CompilerServices.OverloadResolutionPriority(1)]
    public static Task Retry(int times, Func<Task> callback, int sleepMilliseconds = 0,
        Func<Exception, bool>? when = null, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(callback);
        return Retry(times, async () => { await callback(); return true; }, sleepMilliseconds, when, cancellationToken);
    }

    public static string BasePath(string path = "") =>
        Path.Combine(ServiceScope.Current.GetRequiredService<IHostEnvironment>().ContentRootPath, path);
    public static string AppPath(string path = "") => BasePath(Path.Combine("app", path));
    public static string StoragePath(string path = "") => BasePath(Path.Combine("storage", path));
    public static string ResourcePath(string path = "") => BasePath(Path.Combine("resources", path));
    public static string PublicPath(string path = "") =>
        Path.Combine(ServiceScope.Current.GetService<IWebHostEnvironment>()?.WebRootPath is { Length: > 0 } root
            ? root : BasePath("wwwroot"), path);
}

internal sealed class OnceCache
{
    readonly ConcurrentDictionary<(string, Type), Lazy<object?>> values = new();

    public T Get<T>(string key, Func<T> callback) =>
        (T)values.GetOrAdd((key, typeof(T)), _ => new Lazy<object?>(() => callback())).Value!;
}
