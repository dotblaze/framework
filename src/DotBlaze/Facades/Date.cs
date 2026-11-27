namespace DotBlaze;

/// <summary>Application wall clock. Overrides are isolated to the current async flow.</summary>
public static class Date
{
    static readonly AsyncLocal<TimeProvider?> clock = new();
    public static TimeProvider Provider => clock.Value ?? ServiceScope.TryCurrent?.GetService<TimeProvider>() ?? TimeProvider.System;
    public static DateTimeOffset UtcNow => Provider.GetUtcNow();
    public static DateTimeOffset Now => Provider.GetLocalNow();
    public static DateOnly Today => DateOnly.FromDateTime(Now.DateTime);

    /// <summary>Use a clock until the returned scope is disposed. Call directly in the owning async method.</summary>
    public static IDisposable Use(TimeProvider provider)
    {
        ArgumentNullException.ThrowIfNull(provider);
        var scope = new ClockScope(clock.Value);
        clock.Value = provider;
        return scope;
    }

    public static FrozenClock Freeze(DateTimeOffset instant)
    {
        var frozen = new FrozenClock(instant, Provider.LocalTimeZone);
        frozen.Scope = Use(frozen);
        return frozen;
    }

    sealed class ClockScope(TimeProvider? previous) : IDisposable
    {
        bool disposed;
        public void Dispose()
        {
            if (disposed) return;
            clock.Value = previous;
            disposed = true;
        }
    }
}

/// <summary>A frozen wall clock; advancing it changes timestamps and expiration checks, not real timers.</summary>
public sealed class FrozenClock : TimeProvider, IDisposable
{
    long ticks;
    readonly object gate = new();
    readonly TimeZoneInfo zone;
    internal IDisposable? Scope;
    internal FrozenClock(DateTimeOffset instant, TimeZoneInfo zone) { ticks = instant.UtcTicks; this.zone = zone; }
    public override DateTimeOffset GetUtcNow() => new(Interlocked.Read(ref ticks), TimeSpan.Zero);
    public override TimeZoneInfo LocalTimeZone => zone;
    public void Advance(TimeSpan by)
    {
        if (by < TimeSpan.Zero) throw new ArgumentOutOfRangeException(nameof(by));
        lock (gate) Interlocked.Exchange(ref ticks, GetUtcNow().Add(by).UtcTicks);
    }
    public void Dispose() => Interlocked.Exchange(ref Scope, null)?.Dispose();
}
