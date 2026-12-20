using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using DotBlaze.Settings;

namespace DotBlaze.Pennant;

public sealed record Rollout(bool Enabled, int Percent, Dictionary<string, bool>? Overrides = null);
public interface IFlag
{
    Task<bool> Active(string user);
}

public sealed class FakeFlag(bool fallback = false) : IFlag
{
    readonly Dictionary<string, bool> values = new(StringComparer.Ordinal);
    public void Set(string user, bool enabled) => values[user] = enabled;
    public Task<bool> Active(string user) => Task.FromResult(values.GetValueOrDefault(user, fallback));
}

public sealed class Flag(string name, string tenant, Func<Rollout, Task> audit) : IFlag
{
    Setting<Rollout> Store => new("flag." + name, new(false, 0), r => r.Percent is >= 0 and <= 100, tenant);
    public Task Configure(Rollout value, long revision) => DB.Transaction(async () =>
    {
        await Store.Set(value, revision);
        await audit(value);
    });
    public async Task<bool> Active(string user) => Evaluate((await Store.Read()).Value, user);
    public bool Evaluate(Rollout rule, string user)
    {
        if (!rule.Enabled) return false;
        if (rule.Overrides?.TryGetValue(user, out var forced) == true) return forced;
        var hash = SHA256.HashData(Encoding.UTF8.GetBytes($"{tenant}/{name}/{user}"));
        return BinaryPrimitives.ReadUInt32BigEndian(hash) % 100 < rule.Percent;
    }
}
