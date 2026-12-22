using System.Reflection;
using System.Text.Json;
using DotBlaze.Forms.Components;
using DotBlaze.Support;
using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze.Panel.Resources;

internal static class RelationshipRepeater
{
    static INavigation Navigation(object owner, Repeater field, string? connection)
    {
        var navigation = Facade.Resolve<DatabaseManager>().Context(connection).Model.FindEntityType(owner.GetType())?.FindNavigation(field.RelationshipName!);
        if (navigation is not { IsCollection: true, IsOnDependent: false } || navigation.ForeignKey.Properties.Count != 1)
            throw new InvalidOperationException("Relationship repeaters require a mapped has-many relationship with a single key.");
        var childConnection = navigation.TargetEntityType.ClrType.GetCustomAttribute<ConnectionAttribute>()?.Name;
        if (childConnection != connection) throw new InvalidOperationException("Relationship repeaters require the same database connection as their parent.");
        return navigation;
    }
    public static Task<string> Read(object owner, Repeater field, string? connection) =>
        (Task<string>)typeof(RelationshipRepeater).GetMethod(nameof(ReadTyped), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(Navigation(owner, field, connection).TargetEntityType.ClrType).Invoke(null, [owner, field, connection])!;
    public static Task Save(object owner, Repeater field, string value, string? connection) =>
        (Task)typeof(RelationshipRepeater).GetMethod(nameof(SaveTyped), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(Navigation(owner, field, connection).TargetEntityType.ClrType).Invoke(null, [owner, field, value, connection])!;
    /// <summary>The owner's records of the relationship, by key.</summary>
    public static Task<IReadOnlyDictionary<string, object>> Records(object owner, Repeater field, string? connection) =>
        (Task<IReadOnlyDictionary<string, object>>)typeof(RelationshipRepeater).GetMethod(nameof(RecordsTyped), BindingFlags.Static | BindingFlags.NonPublic)!
            .MakeGenericMethod(Navigation(owner, field, connection).TargetEntityType.ClrType).Invoke(null, [owner, field, connection])!;
    static async Task<IReadOnlyDictionary<string, object>> RecordsTyped<TChild>(object owner, Repeater field, string? connection) where TChild : Model<TChild>, new() =>
        (await Query<TChild>(owner, field, connection).Get()).ToDictionary(r => PropertyPath.Format(r.GetKey()), r => (object)r);
    static Query<TChild> Query<TChild>(object owner, Repeater field, string? connection) where TChild : Model<TChild>, new()
    {
        var nav = Navigation(owner, field, connection);
        return PropertyPath.WhereEquals(Model<TChild>.Query(), nav.ForeignKey.Properties.Single().Name,
            nav.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(owner));
    }
    static async Task<string> ReadTyped<TChild>(object owner, Repeater field, string? connection) where TChild : Model<TChild>, new()
    {
        var records = (await Query<TChild>(owner, field, connection).Get()).ToList();
        if (records.Count > field.MaximumItems) throw new InvalidOperationException("Relationship exceeds repeater MaxItems.");
        if (field.OrderColumnName is { } order) records = records.OrderBy(r => PropertyPath.Read(r, order)).ToList();
        var rows = new List<Dictionary<string, string>>();
        foreach (var record in records)
        {
            if (!await Gate.Allows("view", record)) throw new AuthorizationException();
            var row = new Dictionary<string, string> { ["__key"] = PropertyPath.Format(record.GetKey()) };
            foreach (var child in field.ItemFields.Where(f => !MapFormState.IsSplit(f)))
                row[child.Name] = child is Repeater { RelationshipName: not null } nested ? await Read(record, nested, connection) : child.ReadValue(PropertyPath.Read(record, child.Name));
            MapFormState.Hydrate(field.ItemFields, row);
            rows.Add(row);
        }
        return JsonSerializer.Serialize(rows);
    }
    static async Task SaveTyped<TChild>(object owner, Repeater field, string value, string? connection) where TChild : Model<TChild>, new()
    {
        var nav = Navigation(owner, field, connection);
        var fk = nav.ForeignKey.Properties.Single().PropertyInfo!;
        var keyName = nav.TargetEntityType.FindPrimaryKey()!.Properties.Single().Name;
        if (field.OrderColumnName == keyName || field.OrderColumnName == fk.Name) throw new InvalidOperationException("An order column cannot be a relationship key.");
        var existing = (await Query<TChild>(owner, field, connection).Get()).ToDictionary(r => PropertyPath.Format(r.GetKey()));
        var seen = new HashSet<string>();
        var index = 0;
        foreach (var row in field.ReadRows(value))
        {
            var key = row.GetValueOrDefault("__key", "");
            if (key.Length > 0 && (!seen.Add(key) || !existing.ContainsKey(key))) throw new AuthorizationException();
            var record = key.Length == 0 ? new TChild() : existing[key];
            if (!await Gate.Allows(key.Length == 0 ? "create" : "update", key.Length == 0 ? typeof(TChild) : record)) throw new AuthorizationException();
            var schema = global::DotBlaze.Schemas.Schema.Make().Components(field.ItemSchema.ToArray());
            MapFormState.Apply(schema, row);
            var children = schema.Visible(row).OfType<Field>().Where(f => !f.IsDisabled && !MapFormState.IsSplit(f)).ToArray();
            foreach (var child in children)
            {
                if (child is Repeater { RelationshipName: not null }) continue;
                if (child.Name == keyName || child.Name == fk.Name) throw new InvalidOperationException("Relationship keys cannot be editable fields.");
                var prop = typeof(TChild).GetProperty(child.Name) ?? throw new InvalidOperationException("Unknown relationship field.");
                prop.SetValue(record, child.ConvertValue(row.GetValueOrDefault(child.Name, child.DefaultValue), prop.PropertyType));
            }
            fk.SetValue(record, nav.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(owner));
            if (field.OrderColumnName is { } order) { var prop = typeof(TChild).GetProperty(order)!; prop.SetValue(record, Convert.ChangeType(index, prop.PropertyType)); }
            await record.Save();
            foreach (var nested in children.OfType<Repeater>().Where(f => f.RelationshipName is not null)) await Save(record, nested, row.GetValueOrDefault(nested.Name, nested.DefaultValue), connection);
            index++;
        }
        foreach (var (key, record) in existing.Where(p => !seen.Contains(p.Key)))
        {
            if (!await Gate.Allows("delete", record)) throw new AuthorizationException();
            await record.Delete();
        }
    }
}
