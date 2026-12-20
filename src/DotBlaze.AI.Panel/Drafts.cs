namespace DotBlaze.AI.Panel;

public sealed record Preview(string Id, string Text, DateTimeOffset Expires);
/// <summary>Keep previews in the current session. Only a server-configured draft writer can run.</summary>
public sealed class Drafts(string tenant, string user, Func<Task<bool>> canDraft, Func<string, Task> writeDraft)
{
    sealed record Pending(string Tenant, string User, Preview Preview);
    const string Key = "ai.panel.preview";

    public async Task<Preview> Prepare(string text)
    {
        if (!await canDraft()) throw new AuthorizationException();
        if (string.IsNullOrWhiteSpace(text) || text.Length > 2000) throw new ArgumentException("Invalid draft.");
        var preview = new Preview(Guid.NewGuid().ToString("N"), text, DateTimeOffset.UtcNow.AddMinutes(5));
        await Session.Put(Key, new Pending(tenant, user, preview));
        return preview;
    }

    public async Task Confirm(string id)
    {
        var pending = await Session.Pull<Pending>(Key);
        if (pending == null || pending.User != user || pending.Tenant != tenant || pending.Preview.Id != id ||
            pending.Preview.Expires <= DateTimeOffset.UtcNow || !await canDraft()) throw new AuthorizationException();
        await writeDraft(pending.Preview.Text);
    }
}
