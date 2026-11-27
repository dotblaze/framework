using System.Text.Json;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

public sealed record StoredConversation(string Id, string Owner, string Agent, int Version, IReadOnlyList<ChatMessage> Messages);

public interface IConversationStore
{
    Task<StoredConversation> Load(string id, string owner, string agent, CancellationToken cancellationToken = default);
    /// <summary>Append one completed turn, rejecting an update based on a stale version.</summary>
    Task<string> Save(StoredConversation? previous, string owner, string agent, IReadOnlyList<ChatMessage> turn, CancellationToken cancellationToken = default);
}

public sealed class DatabaseConversationStore(DatabaseManager database) : IConversationStore
{
    DatabaseConnection Connection => new(database.Context());

    public async Task<StoredConversation> Load(string id, string owner, string agent, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var row = await Connection.Table("ai_conversations").Where("id", id).Where("owner", owner).Where("agent", agent).First()
            ?? throw new KeyNotFoundException("The conversation is unavailable for this owner and agent.");
        return new(id, owner, agent, Convert.ToInt32(row["version"]),
            JsonSerializer.Deserialize<List<ChatMessage>>((string)row["messages"]!, Agent.Json)
                ?? throw new JsonException("Stored conversation messages are null."));
    }

    public async Task<string> Save(StoredConversation? previous, string owner, string agent, IReadOnlyList<ChatMessage> turn, CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(owner);
        ArgumentException.ThrowIfNullOrWhiteSpace(agent);
        if (previous is not null && (previous.Owner != owner || previous.Agent != agent))
            throw new InvalidOperationException("A conversation cannot change owners or agents.");
        var messages = JsonSerializer.Serialize((previous?.Messages ?? []).Concat(turn).ToList(), Agent.Json);
        var now = Date.UtcNow.UtcDateTime;
        if (previous is null)
        {
            var id = Guid.NewGuid().ToString();
            await Connection.Table("ai_conversations").Insert(new { id, owner, agent, messages, version = 1, created_at = now, updated_at = now });
            return id;
        }
        var updated = await Connection.Table("ai_conversations").Where("id", previous.Id).Where("owner", owner).Where("agent", agent)
            .Where("version", previous.Version).Update(new { messages, version = previous.Version + 1, updated_at = now });
        if (updated != 1) throw new InvalidOperationException("The conversation changed during generation. Reload it before sending another prompt.");
        return previous.Id;
    }
}

[Migration("2026_11_27_000004_create_ai_conversations_table")]
public sealed class CreateAiConversationsTable : Migration
{
    public override void Up() => Schema.Create("ai_conversations", t =>
    {
        t.String("id", 36);
        t.Primary("id");
        t.String("owner").Index();
        t.String("agent");
        t.Integer("version");
        t.Text("messages");
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("ai_conversations");
}
