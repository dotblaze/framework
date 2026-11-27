namespace DotBlaze;

/// <summary>Holds the active <see cref="IServiceProvider"/> per async flow (request, job, command).</summary>
public static class ServiceScope
{
    static readonly AsyncLocal<IServiceProvider?> current = new();

    public static IServiceProvider Current => current.Value ?? throw new InvalidOperationException(
        "No active service scope. Facades can only be used inside an HTTP request, " +
        "or inside ServiceScope.Run(...) for jobs, commands, and background code.");

    /// <summary>The active scope, or null if there is none.</summary>
    public static IServiceProvider? TryCurrent => current.Value;

    /// <summary>Run code outside a request (job, CLI, background) with its own DI scope.</summary>
    public static async Task Run(IServiceProvider root, Func<Task> work)
    {
        await using var scope = root.CreateAsyncScope();
        await Use(scope.ServiceProvider, work);
    }

    /// <summary>Use an existing provider (e.g. HttpContext.RequestServices) as the active scope.</summary>
    internal static async Task Use(IServiceProvider services, Func<Task> work)
    {
        // Set inside an async method: the value reverts to its previous state when this method completes.
        current.Value = services;
        using var context = Context.Bind(services);
        using var logContext = services.GetService<ILoggerFactory>()?.CreateLogger("DotBlaze.Context").BeginScope(new ContextLogScope(Context.Bound));
        await work();
    }
}
