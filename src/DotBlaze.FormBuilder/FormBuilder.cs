using DotBlaze.Settings;

namespace DotBlaze.FormBuilder;

public sealed record Field(string Name, string Type, bool Required, string? DependsOn = null, string? EqualsValue = null);
public sealed record Answer(long Revision, Dictionary<string, string> Values);

public sealed class Form(string scope, string name)
{
    Setting<Field[]> Published => new("forms." + name, [], Valid, scope);
    Setting<Field[]> Version(long revision) => new($"forms.{name}.{revision}", [], Valid, scope);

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
        await Published.Set(fields, revision);
        await Version(revision + 1).Set(fields, 0);
    });
    public Task<SettingValue<Field[]>> Read(long? revision = null) => (revision.HasValue ? Version(revision.Value) : Published).ReadFresh();

    // Hosts authorize reads and submissions before resolving the server-owned scope and form name.
    Setting<Answer?> Response(Guid id) => new($"answers.{name}.{id:N}", null, scope: scope);
    public async Task<Guid> Store(long revision, Dictionary<string, string> input)
    {
        var id = Guid.NewGuid();
        await DB.Transaction(() => Submit(revision, input, answer => Response(id).Set(answer, 0)));
        return id;
    }
    public async Task<Answer?> Find(Guid id) => (await Response(id).Read()).Value;

    public async Task<Answer> Submit(long revision, Dictionary<string, string> input, Func<Answer, Task> save)
    {
        var current = await Published.ReadFresh();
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
