namespace DotBlaze;

/// <summary>A typed asynchronous middleware pipeline. Handlers run in registration order.</summary>
public static class Pipeline
{
    public static PendingPipeline<T> Send<T>(T value) => new(value);
}

public interface IPipe<T>
{
    Task<T> Handle(T value, Func<T, Task<T>> next);
}

public sealed class PendingPipeline<T>(T value)
{
    readonly List<Func<T, Func<T, Task<T>>, Task<T>>> pipes = [];

    public PendingPipeline<T> Through(params Func<T, Func<T, Task<T>>, Task<T>>[] handlers)
    {
        ArgumentNullException.ThrowIfNull(handlers);
        foreach (var handler in handlers)
        {
            ArgumentNullException.ThrowIfNull(handler);
            pipes.Add(handler);
        }
        return this;
    }

    public PendingPipeline<T> Through<TPipe>() where TPipe : class, IPipe<T>
    {
        pipes.Add(async (input, next) =>
        {
            if (ServiceScope.Current.GetService<TPipe>() is { } registered) return await registered.Handle(input, next);
            var handler = ActivatorUtilities.CreateInstance<TPipe>(ServiceScope.Current);
            try { return await handler.Handle(input, next); }
            finally
            {
                if (handler is IAsyncDisposable asynchronous) await asynchronous.DisposeAsync();
                else if (handler is IDisposable disposable) disposable.Dispose();
            }
        });
        return this;
    }

    public Task<T> Then(Func<T, Task<T>> destination)
    {
        ArgumentNullException.ThrowIfNull(destination);
        var next = destination;
        foreach (var pipe in pipes.AsEnumerable().Reverse())
        {
            var tail = next;
            next = input => pipe(input, tail);
        }
        return next(value);
    }

    public Task<T> ThenReturn() => Then(Task.FromResult);
}
