using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotBlaze.Forms.Components;
using DotBlaze.Schemas;
using DotBlaze.Widgets;
using ComponentAction = DotBlaze.Actions.Action;

namespace DotBlaze.Components;
using Schema = DotBlaze.Schemas.Schema;

/// <summary>Server-side declarations for one ordinary Live component; never serialized.</summary>
public sealed partial class ComponentHost
{
    static readonly ConditionalWeakTable<LiveComponent, ComponentHost> Hosts = new();
    internal static readonly ILiveExtension Extension = new Lifecycle();
    internal readonly LiveComponent Owner;
    internal ComponentState State => ((IHasComponents)Owner).Components;
    internal readonly Dictionary<string, FormDefinition> Forms = [];
    internal readonly Dictionary<string, SchemaDefinition> Schemas = [];
    internal readonly Dictionary<string, TableDefinition> Tables = [];
    internal readonly Dictionary<string, ComponentAction> Actions = [];
    internal readonly Dictionary<string, Widget> Widgets = [];
    ComponentHost(LiveComponent owner) => Owner = owner;

    public static ComponentHost For(LiveComponent owner)
    {
        if (owner is not IHasComponents) throw new InvalidOperationException("Implement IHasComponents on this Live component.");
        if (Hosts.TryGetValue(owner, out var existing)) return existing;
        var host = new ComponentHost(owner);
        Hosts.Add(owner, host);
        try { ((IHasComponents)owner).DefineComponents(host); }
        catch { Hosts.Remove(owner); throw; }
        return host;
    }

    static void Name(string name)
    {
        if (!Regex.IsMatch(name, "^[a-z][a-z0-9_-]*$")) throw new ArgumentException("Component names must be lowercase identifiers.");
    }
    public void Form(string name, Schema schema, Func<Task<IReadOnlyDictionary<string, string>>>? fill = null)
    {
        Name(name);
        if (schema.Flatten().OfType<Repeater>().Any(f => f.RelationshipName is not null)) throw new NotSupportedException("Standalone relationship repeaters require explicit application persistence.");
        Forms.Add(name, new(schema, fill));
    }
    public void Schema(string name, Schema schema, Func<Task<object?>>? record = null)
    {
        Name(name); Schemas.Add(name, new(schema, record));
    }
    public void Infolist(string name, Schema schema, Func<Task<object?>> record) => Schema(name, schema, record);
    public void Action(ComponentAction action)
    {
        foreach (var item in action.Flatten())
        {
            CheckAction(item); Name(item.Name); Actions.Add(item.Name, item);
        }
    }
    internal static void CheckAction(ComponentAction action)
    {
        if (action.FormSchema.Flatten().Any(f => f is FileUpload or IItemsField)) throw new NotSupportedException("Use a named form for standalone uploads and item fields, not an action modal.");
    }
    public void Widget(string name, Widget widget) { Name(name); Widgets.Add(name, widget); }

    public async Task Fill(string name, IReadOnlyDictionary<string, string>? values = null)
    {
        var form = Forms.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown form.", nameof(name));
        values ??= form.Fill is null ? new Dictionary<string, string>() : await form.Fill();
        var fields = form.Schema.Flatten().OfType<Field>().ToArray();
        foreach (var key in State.Items.Keys.Where(k => k.StartsWith(ItemKey(FormPath(name) + "."), StringComparison.Ordinal)).ToArray()) State.Items.Remove(key);
        State.Forms[name] = fields.ToDictionary(f => f.Name, f => values.GetValueOrDefault(f.Name, f.DefaultValue));
        State.Original[name] = new(State.Forms[name]);
        PrepareItems(FormPath(name), form.Schema.Items, State.Forms[name]);
        State.Uploads[name] = fields.OfType<FileUpload>().Where(f => !f.IsMultiple).ToDictionary(f => f.Name, _ => (LiveFile?)null);
        State.MultipleUploads[name] = fields.OfType<FileUpload>().Where(f => f.IsMultiple).ToDictionary(f => f.Name, _ => new List<LiveFile>());
        foreach (var field in fields) Owner.ResetErrors(FormPath(name) + "." + field.Name);
    }

    public async Task<IReadOnlyDictionary<string, string>> GetState(string name)
    {
        var form = Forms.GetValueOrDefault(name) ?? throw new ArgumentException("Unknown form.", nameof(name));
        if (!State.Forms.TryGetValue(name, out var values)) await Fill(name);
        values = State.Forms[name];
        AssembleItems(FormPath(name), form.Schema.Items, values);
        return await Validate(form.Schema, values, FormPath(name));
    }

    internal async Task<IReadOnlyDictionary<string, string>> Validate(Schema schema, Dictionary<string, string> values, string path)
    {
        var result = new Dictionary<string, string>();
        var invalid = false;
        foreach (var field in schema.Visible(values).OfType<Field>().Where(f => !f.IsDisabled))
        {
            Owner.ResetErrors(path + "." + field.Name);
            var value = values.GetValueOrDefault(field.Name, field.DefaultValue);
            if ((field is FileUpload upload && path.StartsWith("Components.Forms.", StringComparison.Ordinal)
                ? ValidateUpload(path[17..], upload, value) : await field.ValidateAsync(value, values)) is { } error)
            { Owner.AddError(path + "." + field.Name, error); invalid = true; }
            else if (field.IsDehydrated) result[field.Name] = value;
        }
        if (invalid) throw new LiveValidationException();
        return result;
    }

    internal static string FormPath(string name) => "Components.Forms." + name;
    internal sealed record FormDefinition(Schema Schema, Func<Task<IReadOnlyDictionary<string, string>>>? Fill);
    internal sealed record SchemaDefinition(Schema Schema, Func<Task<object?>>? Record);

    sealed class Lifecycle : ILiveExtension
    {
        public async Task Boot(LiveComponent component)
        {
            var host = For(component);
            if (host.State is null) throw new LiveException("Component state is required.");
            foreach (var (name, _) in host.Forms)
                if (!host.State.Forms.ContainsKey(name)) await host.Fill(name);
            foreach (var name in host.Tables.Keys) host.State.Tables.TryAdd(name, new() { Filters = host.Tables[name].Settings.FilterDefinitions.SelectMany(f => f.DefaultState).ToDictionary(p => p.Key, p => p.Value) });
        }
        public Task Updating(LiveComponent component, string property, object? value)
        {
            if (!string.Equals(property.Split('.')[0], nameof(IHasComponents.Components), StringComparison.OrdinalIgnoreCase)) return Task.CompletedTask;
            var host = For(component);
            if (value is not ComponentState next) throw new LiveException("Invalid component state.");
            host.CheckState(next);
            return Task.CompletedTask;
        }
        public Task Updated(LiveComponent component, string property)
        {
            var host = For(component);
            var parts = property.Split('.');
            if (parts is ["Components", "Tables", var table, var member, ..] && host.State.Tables.TryGetValue(table, out var state) && member != "Selected" && member != "Page")
            { state.Page = 1; state.Selected.Clear(); }
            if (parts is ["Components", "Forms", var form, var fieldName] && host.Forms.TryGetValue(form, out var definition))
            {
                var values = host.State.Forms[form];
                var field = definition.Schema.Visible(values).OfType<Field>().SingleOrDefault(f => f.Name == fieldName);
                field?.AfterUpdate?.Invoke(values, values.GetValueOrDefault(fieldName, ""));
            }
            foreach (var (name, declaredForm) in host.Forms) host.AssembleItems(FormPath(name), declaredForm.Schema.Items, host.State.Forms[name]);
            return Task.CompletedTask;
        }
        public Task<bool> Call(LiveComponent component, string method, IReadOnlyList<JsonElement> arguments) => For(component).Dispatch(method, arguments);
    }

    void CheckState(ComponentState next)
    {
        if (next.Forms is null || next.Tables is null || next.ActionData is null || next.WidgetFilters is null || next.Items is null || next.Original is null || next.Uploads is null || next.MultipleUploads is null || next.LoadedWidgets is null || next.ActionOriginal is null)
            throw new LiveException("Component state cannot be null.");
        foreach (var (name, values) in next.Forms)
        {
            if (!Forms.TryGetValue(name, out var form) || values is null || values.Values.Any(v => v is null)) throw new LiveException("Unknown form or invalid values.");
            var allowed = form.Schema.Visible(State.Forms[name]).OfType<Field>().Where(f => !f.IsDisabled && !f.IsReadOnly).Select(f => f.Name).ToHashSet();
            foreach (var key in values.Keys.Union(State.Forms[name].Keys))
                if (values.GetValueOrDefault(key) != State.Forms[name].GetValueOrDefault(key) && !allowed.Contains(key)) throw new AuthorizationException();
        }
        if (!next.Forms.Keys.ToHashSet().SetEquals(State.Forms.Keys)) throw new LiveException("Forms cannot be removed.");
        if (!next.Items.Keys.ToHashSet().SetEquals(State.Items.Keys)) throw new LiveException("Item collections cannot be added or removed directly.");
        foreach (var (key, rows) in next.Items)
        {
            var (field, before) = Item(key);
            if (rows is null || rows.Count != before.Count || rows.Count > field.MaximumItems) throw new LiveException("Use item actions to change the row count.");
            for (var i = 0; i < rows.Count; i++)
            {
                var row = rows[i];
                if (row is null || row.Values.Any(v => v is null)) throw new LiveException("Invalid row.");
                var allowed = DotBlaze.Schemas.Schema.Make().Components(field.SchemaFor(before[i]).ToArray()).Visible(before[i]).OfType<Field>().Where(f => !f.IsDisabled && !f.IsReadOnly).Select(f => f.Name).ToHashSet();
                foreach (var name in row.Keys.Union(before[i].Keys))
                    if (row.GetValueOrDefault(name) != before[i].GetValueOrDefault(name) && !allowed.Contains(name)) throw new AuthorizationException();
            }
        }
        foreach (var (name, state) in next.Tables)
        {
            if (!Tables.TryGetValue(name, out var table) || state is null || state.Search is null || state.Sort is null || state.PerPage is null || state.Filters is null || state.Selected is null || state.Search.Length > 200 || state.Page < 1 || state.Page > 1000000 || state.Selected.Count > 1000 || state.Selected.Any(string.IsNullOrWhiteSpace)) throw new LiveException("Invalid table state.");
            if (state.Sort.Length > 0 && !table.Settings.ColumnDefinitions.Any(c => c.Name == state.Sort && c.IsSortable)) throw new LiveException("Unknown sortable column.");
            if (state.Filters.Any(p => p.Value is null || !table.Settings.FilterDefinitions.Any(f => f.Name == p.Key))) throw new LiveException("Unknown filter.");
            foreach (var filter in table.Settings.FilterDefinitions)
                if (filter.Validate(state.Filters) is { } error) throw new LiveException(error);
            if (state.PerPage.Length > 0 && (!int.TryParse(state.PerPage, out var size) || !table.Settings.PageOptionsOrDefault().Contains(size))) throw new LiveException("Invalid page size.");
        }
        if (!next.Tables.Keys.ToHashSet().SetEquals(State.Tables.Keys)) throw new LiveException("Tables cannot be removed.");
        foreach (var (name, filter) in next.WidgetFilters)
            if (!Widgets.TryGetValue(name, out var widget) || widget is not ChartWidget chart || filter is null || chart.GetFilters()?.ContainsKey(filter) != true) throw new LiveException("Invalid widget filter.");
        foreach (var (formName, files) in next.Uploads)
        {
            if (!Forms.TryGetValue(formName, out var form) || files is null) throw new LiveException("Invalid upload state.");
            foreach (var name in files.Keys)
                if (!form.Schema.Visible(State.Forms[formName]).OfType<FileUpload>().Any(f => f.Name == name && !f.IsMultiple && !f.IsDisabled)) throw new AuthorizationException();
        }
        foreach (var (formName, files) in next.MultipleUploads)
        {
            if (!Forms.TryGetValue(formName, out var form) || files is null) throw new LiveException("Invalid upload state.");
            foreach (var (name, list) in files)
                if (list is null || list.Any(f => f is null) || !form.Schema.Visible(State.Forms[formName]).OfType<FileUpload>().Any(f => f.Name == name && f.IsMultiple && !f.IsDisabled && list.Count <= f.MaximumFiles)) throw new AuthorizationException();
        }
        if (next.ActionData.Values.Any(v => v is null)) throw new LiveException("Invalid action data.");
        if (State.Action is null && next.ActionData.Count > 0) throw new AuthorizationException();
        if (State.Action is { } actionName)
        {
            var action = State.ActionTable is { } tableName
                ? Tables[tableName].Settings.RecordActionDefinitions.Concat(Tables[tableName].Settings.ToolbarActionDefinitions).SelectMany(a => a.Flatten()).Single(a => a.Name == actionName)
                : Actions[actionName];
            var allowed = action.FormSchema.Visible(State.ActionData).OfType<Field>().Where(f => !f.IsDisabled && !f.IsReadOnly).Select(f => f.Name).ToHashSet();
            foreach (var key in next.ActionData.Keys.Union(State.ActionData.Keys))
                if (next.ActionData.GetValueOrDefault(key) != State.ActionData.GetValueOrDefault(key) && !allowed.Contains(key)) throw new AuthorizationException();
        }
    }
}
