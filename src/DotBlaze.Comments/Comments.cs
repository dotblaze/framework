namespace DotBlaze.Comments;

using DotBlaze.Settings;

public sealed record Comment(string Author, string Text, DateTimeOffset Created, string[] Mentions);
public sealed class Discussion(string scope, string key, string actor, Func<Task<bool>> canAccess,
    Func<string, Task<bool>> mayMention)
{
    Setting<Comment[]> Thread => new("comments." + key, [], scope: scope);
    public async Task<SettingValue<Comment[]>> Read()
    {
        if (!await canAccess()) throw new AuthorizationException();
        return await Thread.Read();
    }
    public async Task Add(string body, long revision, params string[] mentions)
    {
        if (string.IsNullOrWhiteSpace(body) || body.Length > 2000 || mentions.Length > 10) throw new ArgumentException();
        var current = await Read();
        if (current.Revision != revision) throw new StaleSettingException();
        if (current.Value.Length >= 100) throw new InvalidOperationException("Discussion full.");
        var targets = mentions.Distinct().ToArray();
        foreach (var target in targets) if (!await mayMention(target)) throw new AuthorizationException();
        await Thread.Set([.. current.Value, new(actor, body, DateTimeOffset.UtcNow, targets)], revision);
    }
}
