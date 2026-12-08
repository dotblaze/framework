using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

public sealed record StoredConversation(string Id, string Owner, string Agent, int Version, IReadOnlyList<ChatMessage> Messages)
{
    public int MessageCount { get; init; } = Messages.Count;
}
public sealed record ConversationSummary(string Id, string Title, int Version, DateTime UpdatedAt);
public sealed record StoredConversationMessage(string Id, ChatMessage Message, DateTime CreatedAt);

public interface IConversationStore
{
    Task<StoredConversation> Load(string id, string owner, string agent, CancellationToken cancellationToken = default);
    async Task<StoredConversation> LoadRecent(string id, string owner, string agent, int maxTurns, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTurns, 1);
        var stored = await Load(id, owner, agent, cancellationToken);
        return stored with { Messages = Agent.Context(stored.Messages, maxTurns) };
    }
    /// <summary>Append one completed turn, rejecting an update based on a stale version.</summary>
    Task<string> Save(StoredConversation? previous, string owner, string agent, IReadOnlyList<ChatMessage> turn, CancellationToken cancellationToken = default);
    Task<Paginator<ConversationSummary>> Paginate(string owner, string agent, int perPage = 20, int page = 1, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This conversation store does not support listing.");
    Task<Paginator<StoredConversationMessage>> PaginateMessages(string id, string owner, string agent, int perPage = 20, int page = 1, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This conversation store does not support pagination.");
    Task Delete(string id, string owner, string agent, CancellationToken cancellationToken = default) =>
        throw new NotSupportedException("This conversation store does not support deletion.");
}

public sealed class DatabaseConversationStore(DatabaseManager database, IConfiguration config) : IConversationStore
{
    DatabaseConnection Connection => new(database.Context());
    string ConversationsTable => config["ai:conversations:tables:conversations"] ?? "agent_conversations";
    string MessagesTable => config["ai:conversations:tables:messages"] ?? "agent_conversation_messages";

    public async Task<StoredConversation> Load(string id, string owner, string agent, CancellationToken cancellationToken = default)
    {
        var row = await Conversation(id, owner, agent, cancellationToken);
        var userId = UserId(owner);
        var rows = await Connection.Table(MessagesTable).Where("conversation_id", id).Where("user_id", userId).Get();
        if (rows.Count == 0 || rows.Any(message => (string)message["agent"]! != agent))
            throw new KeyNotFoundException("The conversation is unavailable for this owner and agent.");
        var messages = rows.OrderBy(message => JsonSerializer.Deserialize<JsonElement>((string)message["meta"]!, Agent.Json)
                .GetProperty("sequence").GetInt32())
            .SelectMany(message => JsonSerializer.Deserialize<List<ChatMessage>>((string)message["steps"]!, Agent.Json)
                ?? throw new JsonException("Stored conversation messages are null.")).ToList();
        return new(id, owner, agent, Convert.ToInt32(row["version"]), messages);
    }

    public async Task<Paginator<ConversationSummary>> Paginate(string owner, string agent, int perPage = 20, int page = 1, CancellationToken cancellationToken = default)
    {
        Page(perPage, page);
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        var userId = UserId(owner);
        var c = ConversationsTable;
        var m = MessagesTable;
        var result = await Connection.Table(c).Join(m, c + ".id", "=", m + ".conversation_id")
            .Where(c + ".user_id", userId).Where(m + ".user_id", userId).Where(m + ".agent", agent)
            .Select(c + ".id", c + ".title", c + ".version", c + ".updated_at").Distinct()
            .OrderByDesc(c + ".updated_at").OrderByDesc(c + ".id").Paginate(perPage, page);
        cancellationToken.ThrowIfCancellationRequested();
        return new(new(result.Items.Select(row => new ConversationSummary((string)row["id"]!, (string)row["title"]!,
            Convert.ToInt32(row["version"]), Timestamp(row["updated_at"]!)))), result.Total, perPage, page);
    }

    public async Task<StoredConversation> LoadRecent(string id, string owner, string agent, int maxTurns, CancellationToken cancellationToken = default)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(maxTurns, 1);
        var row = await Conversation(id, owner, agent, cancellationToken);
        TableQuery Query() => Connection.Table(MessagesTable).Where("conversation_id", id).Where("user_id", UserId(owner)).Where("agent", agent);
        var query = Query();
        var count = checked((int)await query.Count());
        var starts = await Query().Where("role", "user").Select("meta").OrderByDesc(Sequence).Take(maxTurns).Get();
        var first = starts.Count == 0 ? 0 : JsonSerializer.Deserialize<JsonElement>((string)starts[^1]["meta"]!).GetProperty("sequence").GetInt32();
        var rows = await query.Where(q => q.WhereRaw(Sequence.Sql + " >= ?", first).OrWhere("role", "system").OrWhere("role", "developer"))
            .OrderBy(Sequence).Get();
        cancellationToken.ThrowIfCancellationRequested();
        var messages = rows.SelectMany(message => JsonSerializer.Deserialize<List<ChatMessage>>((string)message["steps"]!, Agent.Json)
            ?? throw new JsonException("Stored conversation messages are null.")).ToList();
        return new(id, owner, agent, Convert.ToInt32(row["version"]), messages) { MessageCount = count };
    }

    public async Task<Paginator<StoredConversationMessage>> PaginateMessages(string id, string owner, string agent, int perPage = 20, int page = 1, CancellationToken cancellationToken = default)
    {
        Page(perPage, page);
        await Conversation(id, owner, agent, cancellationToken);
        var result = await Connection.Table(MessagesTable).Where("conversation_id", id).Where("user_id", UserId(owner)).Where("agent", agent)
            .OrderByDesc(Sequence).Paginate(perPage, page);
        cancellationToken.ThrowIfCancellationRequested();
        return new(new(result.Items.Select(row => new StoredConversationMessage((string)row["id"]!,
            JsonSerializer.Deserialize<List<ChatMessage>>((string)row["steps"]!, Agent.Json)!.Single(),
            Timestamp(row["created_at"]!)))), result.Total, perPage, page);
    }

    public async Task Delete(string id, string owner, string agent, CancellationToken cancellationToken = default)
    {
        var connection = Connection;
        await connection.Transaction(async () =>
        {
            var row = await Conversation(id, owner, agent, cancellationToken);
            var deleted = await connection.Table(ConversationsTable).Where("id", id).Where("user_id", UserId(owner))
                .Where("version", row["version"]).Delete();
            if (deleted != 1) throw new InvalidOperationException("The conversation changed during deletion.");
            await connection.Table(MessagesTable).Where("conversation_id", id).Where("user_id", UserId(owner)).Where("agent", agent).Delete();
            cancellationToken.ThrowIfCancellationRequested();
        });
    }

    async Task<Dictionary<string, object?>> Conversation(string id, string owner, string agent, CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(id);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        var userId = UserId(owner);
        var row = await Connection.Table(ConversationsTable).Where("id", id).Where("user_id", userId).First();
        var messages = Connection.Table(MessagesTable).Where("conversation_id", id).Where("user_id", userId);
        if (row is null || !await messages.Exists() || await messages.Where("agent", "!=", agent).Exists())
            throw new KeyNotFoundException("The conversation is unavailable for this owner and agent.");
        return row;
    }

    // Read the existing sequence metadata in SQL so pagination never loads the entire message history.
    RawExpression Sequence => DB.Raw(database.Context().Database.ProviderName switch
    {
        { } name when name.Contains("SqlServer") => "CAST(JSON_VALUE(meta, '$.sequence') AS int)",
        { } name when name.Contains("MySql", StringComparison.OrdinalIgnoreCase) => "CAST(JSON_UNQUOTE(JSON_EXTRACT(meta, '$.sequence')) AS UNSIGNED)",
        { } name when name.Contains("Npgsql") => "CAST(CAST(meta AS json)->>'sequence' AS integer)",
        { } name when name.Contains("Oracle") => "JSON_VALUE(TO_CLOB(\"meta\"), '$.sequence' RETURNING NUMBER)",
        _ => "CAST(json_extract(meta, '$.sequence') AS INTEGER)",
    });

    static DateTime Timestamp(object value) => DateTime.SpecifyKind(Convert.ToDateTime(value, CultureInfo.InvariantCulture), DateTimeKind.Utc);
    static void Page(int perPage, int page)
    {
        if (perPage is < 1 or > 100) throw new ArgumentOutOfRangeException(nameof(perPage));
        ArgumentOutOfRangeException.ThrowIfLessThan(page, 1);
        _ = checked((page - 1) * perPage);
    }

    public async Task<string> Save(StoredConversation? previous, string owner, string agent, IReadOnlyList<ChatMessage> turn, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var userId = UserId(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        if (turn.Count == 0) throw new ArgumentException("A completed turn must contain messages.", nameof(turn));
        if (previous is not null && (previous.Owner != owner || previous.Agent != agent))
            throw new InvalidOperationException("A conversation cannot change owners or agents.");
        var connection = Connection;
        var conversationsTable = ConversationsTable;
        var messagesTable = MessagesTable;
        var id = previous?.Id ?? Guid.NewGuid().ToString();
        var now = Date.UtcNow.UtcDateTime;
        var rows = turn.Select((message, index) => new
        {
            id = Guid.NewGuid().ToString(),
            conversation_id = id,
            user_id = userId,
            agent,
            role = message.Role.Value,
            content = message.Text,
            attachments = JsonSerializer.Serialize(message.Contents.Where(content => content is DataContent or UriContent or HostedFileContent).ToList(), Agent.Json),
            steps = JsonSerializer.Serialize(new[] { message }, Agent.Json),
            usage = JsonSerializer.Serialize(message.Contents.OfType<UsageContent>().Select(content => content.Details).ToList(), Agent.Json),
            meta = JsonSerializer.Serialize(new { sequence = (previous?.MessageCount ?? 0) + index }, Agent.Json),
            status = "completed",
            created_at = now,
            updated_at = now,
        }).ToList();
        await connection.Transaction(async () =>
        {
            if (previous is null)
            {
                var title = turn.FirstOrDefault(message => message.Role == ChatRole.User)?.Text ?? "";
                await connection.Table(conversationsTable).Insert(new
                {
                    id, user_id = userId, title = title[..Math.Min(title.Length, 255)],
                    version = 1, created_at = now, updated_at = now,
                });
            }
            else
            {
                var query = connection.Table(messagesTable).Where("conversation_id", id).Where("user_id", userId).Where("agent", agent);
                if (!await query.Exists())
                    throw new KeyNotFoundException("The conversation is unavailable for this owner and agent.");
                var updated = await connection.Table(conversationsTable).Where("id", id).Where("user_id", userId)
                    .Where("version", previous.Version).Update(new { version = previous.Version + 1, updated_at = now });
                if (updated != 1) throw new InvalidOperationException("The conversation changed during generation. Reload it before sending another prompt.");
            }
            foreach (var row in rows)
            {
                cancellationToken.ThrowIfCancellationRequested();
                await connection.Table(messagesTable).Insert(row);
            }
            cancellationToken.ThrowIfCancellationRequested();
        });
        return id;
    }

    static long UserId(string owner) =>
        long.TryParse(owner, NumberStyles.None, CultureInfo.InvariantCulture, out var id)
            ? id : throw new ArgumentException("The database conversation store requires a non-negative numeric user ID.", nameof(owner));
}

[Migration("2026_11_27_000004_create_ai_conversations_table")]
public sealed class CreateAiConversationsTable : Migration
{
    public override void Up()
    {
        Schema.Create(Config.Get("ai.conversations.tables.conversations", "agent_conversations"), t =>
        {
            t.String("id", 36);
            t.Primary("id");
            t.BigInteger("user_id").Nullable();
            t.String("title");
            t.Integer("version").Default(1); // Keep optimistic concurrency independent of timestamp precision.
            t.Timestamps();
            t.Index(["user_id", "updated_at"], "user_updated_at_index");
        });
        Schema.Create(Config.Get("ai.conversations.tables.messages", "agent_conversation_messages"), t =>
        {
            t.String("id", 36);
            t.Primary("id");
            t.String("conversation_id", 36).Index();
            t.BigInteger("user_id").Nullable();
            t.String("agent");
            t.String("role", 25);
            t.Text("content");
            t.Text("attachments");
            t.Text("steps");
            t.Text("usage");
            t.Text("meta");
            t.String("status", 25);
            t.Timestamps();
            t.Index(["conversation_id", "user_id", "updated_at"], "conversation_index");
            t.Index(["user_id", "agent"], "user_index");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists(Config.Get("ai.conversations.tables.messages", "agent_conversation_messages"));
        Schema.DropIfExists(Config.Get("ai.conversations.tables.conversations", "agent_conversations"));
    }
}
