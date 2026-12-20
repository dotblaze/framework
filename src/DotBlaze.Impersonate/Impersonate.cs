namespace DotBlaze.Impersonate;

public sealed record Delegation(string Tenant, string Operator, string Target, string Reason, DateTimeOffset Expires);
/// <summary>Opt-in effective identity for read-only pages. Auth remains the operator.</summary>
public sealed class SupportSession(string tenant, Func<Delegation, Task<bool>> permitted, Func<Delegation, string, Task> audit)
{
    const string Key = "support.delegation";
    public async Task Start(string target, string reason, Func<Task<bool>> reauthenticate)
    {
        if (Auth.Id()?.ToString() is not { } actor || string.IsNullOrWhiteSpace(target) || target == actor || string.IsNullOrWhiteSpace(reason) || reason.Length > 500 ||
            await Session.Has(Key) || !await reauthenticate()) throw new AuthorizationException();
        var entry = new Delegation(tenant, actor, target, reason, Date.UtcNow.AddMinutes(10));
        if (!await permitted(entry)) throw new AuthorizationException();
        await audit(entry, "start");
        await Session.Regenerate();
        await Session.Put(Key, entry);
    }

    public async Task<Delegation?> Current(bool sensitive = false)
    {
        var entry = await Session.Get<Delegation>(Key);
        if (entry == null) return null;
        if (entry.Tenant != tenant || entry.Operator != Auth.Id()?.ToString() ||
            entry.Expires <= Date.UtcNow || !await permitted(entry))
        { await Stop(); throw new AuthorizationException(); }
        if (sensitive) throw new AuthorizationException();
        return entry;
    }

    public async Task<T> ReadAsTarget<T>(Func<Delegation, Task<T>> authorizedRead)
    {
        var claim = await Current() ?? throw new AuthorizationException();
        return await authorizedRead(claim);
    }

    public async Task Stop()
    {
        if (await Session.Pull<Delegation>(Key) is not { } entry) return;
        await Session.Regenerate();
        await audit(entry, "stop");
    }
}
