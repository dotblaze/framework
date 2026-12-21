using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using DotBlaze.Settings;

namespace DotBlaze.FormBuilder;

public sealed record Field(string Name, string Type, bool Required, string? DependsOn = null, string? EqualsValue = null);
public sealed record Answer(long Revision, Dictionary<string, string> Values);

public sealed class Form(string scope, string name)
{
    // Preserve existing keys. Compact only the derived keys that exceed the Settings limit.
    string Key(string prefix, string suffix)
    {
        var key = $"{prefix}.{name}.{suffix}";
        if (key.Length <= 128) return key;
        var digest = Convert.ToHexStringLower(SHA256.HashData(Encoding.UTF8.GetBytes(name)));
        return $"{prefix}-hash.{digest}.{suffix}";
    }

    Setting<Field[]> Version(long revision) => new(Key("formv", revision.ToString(CultureInfo.InvariantCulture)), [], Valid, scope);

    // Older releases stored snapshots under forms.{name}.{revision}. Only a numeric
    // suffix belonging to an actual legacy snapshot needs an alternate publication key.
    async Task<Setting<Field[]>> Published()
    {
        var current = new Setting<Field[]>("forms." + name, [], Valid, scope);
        var dot = name.LastIndexOf('.');
        if (dot < 0 || !long.TryParse(name.AsSpan(dot + 1), NumberStyles.None, CultureInfo.InvariantCulture, out var number)
            || number < 1 || name[dot + 1] == '0') return current;

        var parent = new Form(scope, name[..dot]);
        return (await parent.Read()).Revision >= number && !(await parent.Version(number).ReadFresh()).Overridden
            ? new Setting<Field[]>("formp." + name, [], Valid, scope)
            : current;
    }

    static bool Valid(Field[] fields)
    {
        HashSet<string> previous = [];
        return fields is { Length: <= 64 } && fields.All(f => f != null && f.Type is "text" or "integer" or "email" &&
            !string.IsNullOrWhiteSpace(f.Name) &&
            (f.DependsOn == null || previous.Contains(f.DependsOn)) && previous.Add(f.Name));
    }

    public Task Publish(Field[] fields, long revision) => DB.Transaction(async () =>
    {
        if (!Valid(fields) || fields.Any(f => f.Name.Length > 100 || f.DependsOn != null && string.IsNullOrEmpty(f.EqualsValue)))
            throw new ArgumentException("Invalid field name or condition.");
        var published = await Published();
        await published.Set(fields, revision);
        await Version(revision + 1).Set(fields, 0);
    });
    public async Task<SettingValue<Field[]>> Read(long? revision = null)
    {
        var published = await Published();
        var current = await published.ReadFresh();
        if (revision is not long number) return current;
        if (number < 1 || number > current.Revision) return new([], 0, false);
        var snapshot = await Version(number).ReadFresh();
        if (snapshot.Overridden) return snapshot with { Revision = number };

        var legacyKey = $"forms.{name}.{number.ToString(CultureInfo.InvariantCulture)}";
        if (legacyKey.Length > 128) return snapshot;
        var legacy = await new Setting<Field[]>(legacyKey, [], Valid, scope).ReadFresh();
        if (legacy.Revision > 1) throw new InvalidDataException("Legacy form history was overwritten. Restore the original schema from backup.");
        return legacy.Overridden ? legacy with { Revision = number } : legacy;
    }

    // Hosts authorize reads and submissions before resolving the server-owned scope and form name.
    Setting<Answer?> Response(Guid id) => new(Key("answers", id.ToString("N")), null, scope: scope);
    public async Task<Guid> Store(long revision, Dictionary<string, string> input)
    {
        var id = Guid.NewGuid();
        await DB.Transaction(() => Submit(revision, input, answer => Response(id).Set(answer, 0)));
        return id;
    }
    public async Task<Answer?> Find(Guid id) => (await Response(id).Read()).Value;

    public async Task<Answer> Submit(long revision, Dictionary<string, string> input, Func<Answer, Task> save)
    {
        var current = await Read();
        if (!current.Overridden || current.Revision != revision) throw new StaleSettingException();
        Dictionary<string, string> clean = [];
        HashSet<string> visible = [];
        foreach (var f in current.Value)
        {
            if (f.DependsOn != null && (!clean.TryGetValue(f.DependsOn, out var parent) || parent != f.EqualsValue)) continue;
            visible.Add(f.Name);
            var value = input.GetValueOrDefault(f.Name);
            if (string.IsNullOrWhiteSpace(value) && !f.Required) continue;
            if (string.IsNullOrWhiteSpace(value) || value.Length > 1000 ||
                f.Type == "integer" && !long.TryParse(value, out _) || f.Type == "email" && !System.Net.Mail.MailAddress.TryCreate(value, out _))
                throw new ArgumentException("Invalid field " + f.Name);
            clean.Add(f.Name, value);
        }
        if (input.Keys.Except(visible).Any()) throw new ArgumentException("Unknown or hidden field.");
        var answer = new Answer(revision, clean);
        await save(answer);
        return answer;
    }
}
