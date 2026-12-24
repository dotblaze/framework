using System.Data.Common;
using System.Runtime.CompilerServices;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace DotBlaze;

/// <summary>The servers of a connection with a <c>read</c> section in config/Database.cs.</summary>
internal sealed class ReplicaConfig(IReadOnlyList<DbContextOptions> servers, bool sticky)
{
    public IReadOnlyList<DbContextOptions> Servers => servers;
    public bool Sticky => sticky;

    /// <summary>
    /// One section per host in <paramref name="role"/> ("read" or "write"): the connection's settings, with those of the
    /// role on top.
    /// </summary>
    public static List<IConfigurationSection> Sections(IConfigurationSection connection, string role)
    {
        var own = connection.GetSection(role);
        static Dictionary<string, string?> Settings(IConfigurationSection section) => section.GetChildren()
            .Where(c => c.Value is not null).ToDictionary(c => c.Key, c => c.Value, StringComparer.OrdinalIgnoreCase);
        var settings = Settings(connection);
        var overrides = Settings(own);
        var hosts = own.GetSection("host").GetChildren().Select(h => h.Value).Where(h => !string.IsNullOrEmpty(h)).ToList();
        if (settings.ContainsKey("connection_string") && !overrides.ContainsKey("connection_string") && (overrides.Count > 0 || hosts.Count > 0))
            throw new InvalidOperationException($"Database connection '{connection.Key}' has a connection_string, so its '{role}' section needs one too: the other settings of '{role}' would be ignored.");
        foreach (var (key, value) in overrides) settings[key] = value;

        return (hosts.Count == 0 ? [null] : hosts).ConvertAll(host =>
        {
            var values = new Dictionary<string, string?>(settings, StringComparer.OrdinalIgnoreCase);
            if (host is not null) values["host"] = host;
            return new ConfigurationBuilder().AddInMemoryCollection(values.Select(v => new KeyValuePair<string, string?>($"{connection.Key}:{v.Key}", v.Value)))
                .Build().GetSection(connection.Key);
        });
    }
}

/// <summary>The read server of one <see cref="DotBlazeDbContext"/>, chosen at its first read.</summary>
internal sealed class ReadReplica(ReplicaConfig config) : IAsyncDisposable, IDisposable
{
    // Only the connection of this context is used. It comes from the same provider, so the commands of either fit the other.
    DbContext? server;

    /// <summary>Something was written in this scope, so with <c>sticky</c> its reads must see it.</summary>
    public bool Written { get; set; }

    public bool Usable => !(Written && config.Sticky);

    /// <summary>An open connection to a read server, or null while an earlier reader still uses it.</summary>
    public async Task<DbConnection?> Open(CancellationToken cancellation = default)
    {
        if (server?.Database.GetDbConnection() is { } current)
        {
            if (current.State != System.Data.ConnectionState.Closed) return null;
            await current.OpenAsync(cancellation);
            return current;
        }
        foreach (var (candidate, last) in Candidates())
        {
            try
            {
                var connection = candidate.Database.GetDbConnection();
                await connection.OpenAsync(cancellation);
                server = candidate;
                return connection;
            }
            catch (DbException) when (!last) { await candidate.DisposeAsync(); }
            catch { await candidate.DisposeAsync(); throw; }
        }
        return null;
    }

    public DbConnection? OpenSync()
    {
        if (server?.Database.GetDbConnection() is { } current)
        {
            if (current.State != System.Data.ConnectionState.Closed) return null;
            current.Open();
            return current;
        }
        foreach (var (candidate, last) in Candidates())
        {
            try
            {
                var connection = candidate.Database.GetDbConnection();
                connection.Open();
                server = candidate;
                return connection;
            }
            catch (DbException) when (!last) { candidate.Dispose(); }
            catch { candidate.Dispose(); throw; }
        }
        return null;
    }

    // In random order, so that the load is spread and a server that is down is skipped.
    IEnumerable<(DbContext Server, bool Last)> Candidates()
    {
        var order = config.Servers.ToArray();
        Random.Shared.Shuffle(order);
        return order.Select((options, i) => (new DbContext(options), i == order.Length - 1));
    }

    public void Dispose() => server?.Dispose();
    public ValueTask DisposeAsync() => server?.DisposeAsync() ?? ValueTask.CompletedTask;
}

/// <summary>
/// Sends the SELECT statements of EF Core to a read server. EF gives no hook before it opens the connection, so a pooled
/// connection to the write server is opened as well, but it does no work.
/// </summary>
internal sealed class ReadReplicaRouting : DbCommandInterceptor
{
    public const string WriteTag = "dotblaze:write";
    public static readonly ReadReplicaRouting Instance = new();

    static ReadReplica? Route(DbCommand command, CommandEventData data)
    {
        if (data.Context is not DotBlazeDbContext { Replica: { } replica } db) return null;
        if (data.CommandSource is CommandSource.LinqQuery or CommandSource.FromSqlQuery && IsRead(command.CommandText))
            return replica.Usable && !db.InTransaction ? replica : null;
        // Everything else may have written; a SELECT with this tag has not.
        if (data.CommandSource is not (CommandSource.LinqQuery or CommandSource.FromSqlQuery) || !command.CommandText.Contains(WriteTag, StringComparison.Ordinal))
            replica.Written = true;
        return null;
    }

    /// <summary>A plain SELECT. A WITH statement can write on PostgreSQL, so it counts only when it cannot.</summary>
    internal static bool IsRead(string sql)
    {
        var text = sql.AsSpan();
        while ((text = text.TrimStart()).StartsWith("--"))
        {
            var end = text.IndexOf('\n');
            if (end < 0) return false;
            if (text[2..end].Trim().SequenceEqual(WriteTag)) return false;
            text = text[(end + 1)..];
        }
        if (text.StartsWith("SELECT", StringComparison.OrdinalIgnoreCase)) return !Contains(text, "FOR UPDATE") && !Contains(text, "FOR SHARE") && !Contains(text, "INTO ");
        return text.StartsWith("WITH", StringComparison.OrdinalIgnoreCase)
            && !Contains(text, "INSERT") && !Contains(text, "UPDATE") && !Contains(text, "DELETE") && !Contains(text, "MERGE");
    }

    static bool Contains(ReadOnlySpan<char> sql, string word) => sql.Contains(word, StringComparison.OrdinalIgnoreCase);

    public override async ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result, CancellationToken cancellationToken = default)
    {
        if (result.HasResult || Route(command, data) is not { } replica || await replica.Open(cancellationToken) is not { } connection) return result;
        try
        {
            command.Connection = connection;
            // Disposing the reader gives the connection back.
            return InterceptionResult<DbDataReader>.SuppressWithResult(await command.ExecuteReaderAsync(System.Data.CommandBehavior.CloseConnection, cancellationToken));
        }
        catch { await connection.CloseAsync(); throw; }
    }

    public override InterceptionResult<DbDataReader> ReaderExecuting(DbCommand command, CommandEventData data, InterceptionResult<DbDataReader> result)
    {
        if (result.HasResult || Route(command, data) is not { } replica || replica.OpenSync() is not { } connection) return result;
        try
        {
            command.Connection = connection;
            return InterceptionResult<DbDataReader>.SuppressWithResult(command.ExecuteReader(System.Data.CommandBehavior.CloseConnection));
        }
        catch { connection.Close(); throw; }
    }

    static void Wrote(CommandEventData data)
    {
        if (data.Context is DotBlazeDbContext { Replica: { } replica }) replica.Written = true;
    }

    public override InterceptionResult<int> NonQueryExecuting(DbCommand command, CommandEventData data, InterceptionResult<int> result) { Wrote(data); return result; }
    public override ValueTask<InterceptionResult<int>> NonQueryExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<int> result, CancellationToken cancellationToken = default) { Wrote(data); return ValueTask.FromResult(result); }
    public override InterceptionResult<object> ScalarExecuting(DbCommand command, CommandEventData data, InterceptionResult<object> result) { Wrote(data); return result; }
    public override ValueTask<InterceptionResult<object>> ScalarExecutingAsync(DbCommand command, CommandEventData data, InterceptionResult<object> result, CancellationToken cancellationToken = default) { Wrote(data); return ValueTask.FromResult(result); }
}
