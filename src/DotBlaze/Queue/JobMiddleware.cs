namespace DotBlaze;

/// <summary>Wraps a job's <c>Handle</c>, like Laravel's job middleware. Return a list of them from <see cref="Job.Middleware"/>.</summary>
public interface IJobMiddleware
{
    Task Handle(Job job, Func<Task> next);
}

/// <summary>
/// Run at most <paramref name="maxAttempts"/> jobs with this key per <paramref name="decaySeconds"/>; a job over the limit
/// is released back onto the queue until the window resets (it counts as an attempt, so give such jobs enough <c>Tries</c>).
/// </summary>
public sealed class RateLimited(string key, int maxAttempts, int decaySeconds = 60) : IJobMiddleware
{
    public async Task Handle(Job job, Func<Task> next)
    {
        var limiterKey = "job:" + key;
        if (await RateLimiter.TooManyAttempts(limiterKey, maxAttempts))
            throw new JobReleasedException(Math.Max(1, await RateLimiter.AvailableIn(limiterKey)));
        await RateLimiter.Hit(limiterKey, decaySeconds);
        await next();
    }
}

/// <summary>
/// Never run two jobs with the same key at the same time (a cache lock). A job that finds the lock taken is released
/// back after <c>releaseAfter</c> seconds, or dropped with <see cref="DontRelease"/>.
/// </summary>
public sealed class WithoutOverlapping(string key, int releaseAfter = 0, int expireAfter = 300) : IJobMiddleware
{
    bool release = true;

    /// <summary>Drop an overlapping job instead of putting it back.</summary>
    public WithoutOverlapping DontRelease() { release = false; return this; }

    public async Task Handle(Job job, Func<Task> next)
    {
        var lockHandle = Cache.Lock("job-overlap:" + key, TimeSpan.FromSeconds(expireAfter));
        if (!await lockHandle.Get())
        {
            if (release) throw new JobReleasedException(releaseAfter);
            return;
        }
        try { await next(); }
        finally { await lockHandle.Release(); }
    }
}

/// <summary>Skip the job (it counts as done) when a condition holds: <c>Skip.When(() => user.Unsubscribed)</c>.</summary>
public sealed class Skip(Func<Task<bool>> condition) : IJobMiddleware
{
    public static Skip When(Func<bool> condition) => new(() => Task.FromResult(condition()));
    public static Skip When(Func<Task<bool>> condition) => new(condition);
    public static Skip Unless(Func<bool> condition) => new(() => Task.FromResult(!condition()));

    public async Task Handle(Job job, Func<Task> next)
    {
        if (!await condition()) await next();
    }
}

/// <summary>
/// Protects an unreliable service: after <paramref name="maxAttempts"/> exceptions within <paramref name="decaySeconds"/>, jobs
/// with the same key wait until that window ends instead of running. An exception releases the job instead of failing it, and
/// every release counts as an attempt, so give such jobs enough <c>Tries</c>. A success resets the count.
/// </summary>
public sealed class ThrottlesExceptions(int maxAttempts = 10, int decaySeconds = 600) : IJobMiddleware
{
    string? key;
    int backoff;
    bool report;
    Func<Exception, bool>? when;

    /// <summary>Jobs with the same key share the count (default: the job's class).</summary>
    public ThrottlesExceptions By(string value) { key = value; return this; }
    /// <summary>Seconds to wait before trying again after an exception, while the limit is not reached (default 0).</summary>
    public ThrottlesExceptions Backoff(int seconds) { backoff = seconds; return this; }
    /// <summary>Only count these exceptions; others fail the attempt as usual.</summary>
    public ThrottlesExceptions When(Func<Exception, bool> condition) { when = condition; return this; }
    /// <summary>Also report the exceptions, which are otherwise only counted.</summary>
    public ThrottlesExceptions Report() { report = true; return this; }

    public async Task Handle(Job job, Func<Task> next)
    {
        var limiterKey = "job-exceptions:" + (key ?? job.GetType().FullName);
        if (await RateLimiter.TooManyAttempts(limiterKey, maxAttempts))
            throw new JobReleasedException(Math.Max(1, await RateLimiter.AvailableIn(limiterKey)));
        try { await next(); }
        catch (Exception e) when (e is not JobReleasedException && !job.Cancellation.IsCancellationRequested && when?.Invoke(e) != false)
        {
            if (report && ServiceScope.Current.GetService<ExceptionHandler>() is { } handler)
                await handler.Report(e, (logger, level) => logger.Log(level, e, "{Job} threw an exception", job.GetType().Name));
            var count = await RateLimiter.Hit(limiterKey, decaySeconds);
            throw new JobReleasedException(count >= maxAttempts ? Math.Max(1, await RateLimiter.AvailableIn(limiterKey)) : backoff);
        }
        await RateLimiter.Clear(limiterKey);
    }
}
