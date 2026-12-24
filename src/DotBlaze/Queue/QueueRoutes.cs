namespace DotBlaze;

/// <summary>Dispatched when a job could not be pushed to a connection of a "failover" queue and the next one is tried.</summary>
public sealed record QueueFailedOver(string Connection, string Queue, string Job, Exception Exception);

/// <summary>The default queue and connection per job class, see <see cref="Queue.Route{T}"/>.</summary>
internal sealed class QueueRoutes
{
    readonly List<(Type Type, string? Queue, string? Connection)> routes = [];

    public void Add(Type type, string? queue, string? connection)
    {
        if (queue is null && connection is null) throw new ArgumentException("Name a queue, a connection, or both.");
        lock (routes)
        {
            routes.RemoveAll(r => r.Type == type);
            routes.Add((type, queue, connection));
        }
    }

    /// <summary>The route of the class itself, else of the nearest base class, else of the first registered interface.</summary>
    public (string? Queue, string? Connection) For(Type type)
    {
        lock (routes)
        {
            if (routes.Count == 0) return default;
            for (var t = type; t is not null; t = t.BaseType)
                if (routes.FirstOrDefault(r => r.Type == t) is { Type: not null } match) return (match.Queue, match.Connection);
            var route = routes.FirstOrDefault(r => r.Type.IsInterface && r.Type.IsAssignableFrom(type));
            return (route.Queue, route.Connection);
        }
    }
}
