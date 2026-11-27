using System.Globalization;
using System.Text.Json;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.ArtificialIntelligence;

public sealed record StoredConversation(string Id, string Owner, string Agent, int Version, IReadOnlyList<ChatMessage> Messages);

public interface IConversationStore
{
    Task<StoredConversation> Load(string id, string owner, string agent, CancellationToken cancellationToken = default);
    /// <summary>Append one completed turn, rejecting an update based on a stale version.</summary>
    Task<string> Save(StoredConversation? previous, string owner, string agent, IReadOnlyList<ChatMessage> turn, CancellationToken cancellationToken = default);
}

public sealed class DatabaseConversationStore(DatabaseManager database, IConfiguration config) : IConversationStore
{
    DatabaseConnection Connection => new(database.Context());
    string ConversationsTable => config["ai:conversations:tables:conversations"] ?? "agent_conversations";
    string MessagesTable => config["ai:conversations:tables:messages"] ?? "agent_conversation_messages";

    public async Task<StoredConversation> Load(string id, string owner, string agent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var userId = UserId(owner);
        var row = await Connection.Table(ConversationsTable).Where("id", id).Where("user_id", userId).First()
            ?? throw new KeyNotFoundException("The conversation is unavailable for this owner and agent.");
        var rows = await Connection.Table(MessagesTable).Where("conversation_id", id).Where("user_id", userId).Get();
        if (rows.Count == 0 || rows.Any(message => (string)message["agent"]! != agent))
            throw new KeyNotFoundException("The conversation is unavailable for this owner and agent.");
        var messages = rows.OrderBy(message => JsonSerializer.Deserialize<JsonElement>((string)message["meta"]!, Agent.Json)
                .GetProperty("sequence").GetInt32())
            .SelectMany(message => JsonSerializer.Deserialize<List<ChatMessage>>((string)message["steps"]!, Agent.Json)
                ?? throw new JsonException("Stored conversation messages are null.")).ToList();
        return new(id, owner, agent, Convert.ToInt32(row["version"]), messages);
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
            meta = JsonSerializer.Serialize(new { sequence = (previous?.Messages.Count ?? 0) + index }, Agent.Json),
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
