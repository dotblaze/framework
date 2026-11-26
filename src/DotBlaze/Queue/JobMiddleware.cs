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
