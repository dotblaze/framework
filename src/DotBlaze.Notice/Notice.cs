namespace DotBlaze.Notice;

using DotBlaze.Settings;

public sealed record Announcement(string Text, long Revision, bool Acknowledged);
public sealed class Board(string scope, string key, string actor, Func<Task<bool>> member, Func<Task<bool>> publisher)
{
    Setting<string> Message => new("notice." + key, "", scope: scope);
    Setting<long> Receipt => new("ack." + Convert.ToHexStringLower(System.Security.Cryptography.SHA256.HashData(
        System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new[] { key, actor }))), 0, scope: scope);
    public async Task Publish(string text, long revision)
    {
        if (!await publisher()) throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 4000) throw new ArgumentException();
        await Message.Set(text, revision);
    }
    public async Task<Announcement?> Read()
    {
        if (!await member()) throw new AuthorizationException();
        var item = await Message.Read();
        return item.Overridden ? new(item.Value, item.Revision, (await Receipt.Read()).Value == item.Revision) : null;
    }
    public async Task Acknowledge(long revision)
    {
        var current = await Read();
        if (current?.Revision != revision) throw new StaleSettingException();
        var receipt = await Receipt.Read();
        if (receipt.Value < revision) await Receipt.Set(revision, receipt.Revision);
    }
}
