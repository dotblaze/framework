using System.Linq.Expressions;
using System.Reflection;
using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Schemas;
using DotBlaze.Support;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using Microsoft.AspNetCore.Http;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Resources;
using Schema = global::DotBlaze.Schemas.Schema;

public abstract partial class Resource<T> : global::DotBlaze.Panel.Resource where T : Model<T>, new()
{
    readonly List<Field> legacyFields = [];
    readonly List<TextColumn> legacyColumns = [];
    Schema? form;
    Table<T>? table;
    public override string Slug => System.Text.RegularExpressions.Regex.Replace(typeof(T).Name, "(?<=[a-z])([A-Z])", "-$1").ToLowerInvariant() + "s";
    public override string Label => typeof(T).Name + "s";
    public sealed override Schema FormSchema => form ??= Form(Schema.Make().Components(legacyFields.ToArray()));
    Table<T> Definition => table ??= Table(Tables.Table<T>.Make().Columns(legacyColumns.ToArray()).RecordActions(EditAction.Make(), DeleteAction.Make()));
    public virtual Schema Form(Schema schema) => schema;
    public virtual Schema Infolist(Schema schema) => schema;
    public virtual Table<T> Table(Table<T> table) => table;
    public sealed override IReadOnlyList<Field> Fields => FormSchema.Flatten().OfType<Field>().ToArray();
    public sealed override IReadOnlyList<TextColumn> Columns => Definition.ColumnDefinitions;
    public sealed override IReadOnlyList<SelectFilter> Filters => Definition.FilterDefinitions;
    public sealed override IReadOnlyList<PanelAction> ToolbarActions => Definition.ToolbarActionDefinitions;
    protected virtual Expression<Func<T, long>>? Key => null;
    protected virtual Query<T> Query() => Model<T>.Query();
    public virtual Query<T> GetQuery() => Query();
    public virtual bool IsScopedToTenant => true;
    public virtual string? TenantOwnershipRelationshipName => null;
    protected virtual Query<T> ConstrainQuery(Query<T> query) => query;
    protected virtual Task PrepareRecord(T record, bool creating) => Task.CompletedTask;
    protected virtual Task AfterRecordSaved(T record, bool creating) => Task.CompletedTask;
    internal Query<T> ScopedQuery()
    {
        var query = ConstrainQuery(GetQuery());
        var ownership = TenantOwnership();
        return ownership is null ? query : PropertyPath.WhereEquals(query, ownership.Value.Property.Name, ownership.Value.Value);
    }
    (PropertyInfo Property, object? Value)? TenantOwnership()
    {
        var context = PanelContext.Current;
        if (!IsScopedToTenant || context.Panel?.TenantResolver is not { } resolver) return null;
        if (context.Tenant is null) throw new AuthorizationException();
        var navigation = Facade.Resolve<DatabaseManager>().Context(Connection).Model.FindEntityType(typeof(T))!
            .FindNavigation(TenantOwnershipRelationshipName ?? resolver.OwnershipRelationship);
        if (navigation is null || !navigation.IsOnDependent || navigation.TargetEntityType.ClrType != resolver.ModelType)
            throw new InvalidOperationException($"{typeof(T).Name} requires a mapped tenant ownership relationship.");
        var foreignKey = navigation.ForeignKey.Properties.Single().PropertyInfo ?? throw new InvalidOperationException("Tenant keys cannot be shadow properties.");
        var key = navigation.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(context.Tenant);
        return (foreignKey, key);
    }
    protected virtual Query<T> Search(Query<T> query, string term) => query;
    protected virtual T NewModel() => new();
    public override Task<bool> CanView() => Gate.Allows("viewAny", typeof(T));
    public override Task<bool> CanCreate() => Gate.Allows("create", typeof(T));
    protected virtual Task<bool> CanViewRecord(T record) => Gate.Allows("view", record);
    protected virtual Task<bool> CanEdit(T record) => Gate.Allows("update", record);
    protected virtual Task<bool> CanDelete(T record) => Gate.Allows("delete", record);

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = new(typeof(ListRecords<Resource<T>>), "/"),
        ["create"] = new(typeof(CreateRecord<Resource<T>>), "/create"),
        ["edit"] = new(typeof(EditRecord<Resource<T>>), "/{record}/edit")
    };

    protected string? Connection => typeof(T).GetCustomAttribute<ConnectionAttribute>()?.Name;
    protected string KeyName => Key?.Body is MemberExpression member ? member.Member.Name :
        Facade.Resolve<DatabaseManager>().Context(Connection).Model.FindEntityType(typeof(T))?.FindPrimaryKey()?.Properties.Single().Name
        ?? throw new InvalidOperationException("A resource requires a single model primary key.");
    protected string Id(T record) => PropertyPath.Format(PropertyPath.Read(record, KeyName));
    protected async Task<T> Find(string id)
    {
        object? key;
        try { key = PropertyPath.Convert(id, PropertyPath.Resolve(typeof(T), KeyName)[0].PropertyType); }
        catch (Exception e) when (e is FormatException or OverflowException or ArgumentException) { throw new ModelNotFoundException(typeof(T), id); }
        return await PropertyPath.WhereEquals(ScopedQuery(), KeyName, key).FirstOrFail();
    }
    internal sealed override async Task<object> Owner(string id, bool write)
    {
        var record = await Find(id);
        if (!(write ? await CanEdit(record) : await CanViewRecord(record))) throw new AuthorizationException();
        return record;
    }

    protected void AddField(Expression<Func<T, string>> property, string label, FieldKind kind = FieldKind.Text,
        bool required = false, int maxLength = 255, IReadOnlyDictionary<string, string>? options = null)
    {
        var name = Direct(property);
        Field field = kind switch
        {
            FieldKind.Textarea => Textarea.Make(name).Label(label).Required(required).MaxLength(maxLength),
            FieldKind.Select => Select.Make(name).Label(label).Required(required).MaxLength(maxLength).Options(options ?? throw new ArgumentException("Select options are required.")),
            _ => TextInput.Make(name).Label(label).Required(required).MaxLength(maxLength)
        };
        legacyFields.Add(field);
    }
    protected void AddColumn<TValue>(Expression<Func<T, TValue>> property, string label, bool sortable = false) =>
        legacyColumns.Add(TextColumn.Make(Direct(property)).Label(label).Sortable(sortable));
    static string Direct<TValue>(Expression<Func<T, TValue>> expression) => expression.Body is MemberExpression { Expression: ParameterExpression } member
        ? member.Member.Name : throw new ArgumentException("Use a direct model property.");

    internal sealed override async Task<ResourcePage> List(string search, string sort, bool descending, int page, IReadOnlyDictionary<string, string> filters)
    {
        var query = Definition.Apply(Search(ScopedQuery(), search), search, sort, descending, filters);
        var ordered = sort.Length > 0 || Definition.DefaultSortColumn.Length > 0;
        query = Tables.Table<T>.Order(query, KeyName, !ordered, then: ordered);
        var results = await query.Paginate(Definition.PageSize, page);
        var rows = new List<ResourceRow>();
        foreach (var record in results.Items)
        {
            var actions = new List<PanelAction>();
            foreach (var action in Definition.RecordActionDefinitions)
                if (await Allowed(action, record)) actions.Add(action);
            rows.Add(new(Id(record), Columns.Select(c => c.Display(record)).ToArray(), actions));
        }
        return new(rows, results.Total, page, Math.Max(1, results.LastPage));
    }
    Task<bool> Allowed(PanelAction action, T record) => action.Kind switch
    {
        "view" => CanViewRecord(record), "edit" => CanEdit(record), "delete" => CanDelete(record),
        "custom" => action.Authorization(record), _ => Task.FromResult(false)
    };
    async Task<ResourceForm> ReadForm(T record, string? id)
    {
        var values = new Dictionary<string, string>();
        foreach (var field in Fields)
            values[field.Name] = field is Repeater { RelationshipName: not null } repeater
                ? await RelationshipRepeater.Read(record, repeater, Connection)
                : field.InputType == "password" ? "" : field.ReadValue(PropertyPath.Read(record, field.Name));
        return new(id, values, new Dictionary<string, string>());
    }
    internal sealed override Task<ResourceForm> NewForm() => Task.FromResult(new ResourceForm(null,
        Fields.ToDictionary(f => f.Name, f => f.DefaultValue), new Dictionary<string, string>()));
    internal sealed override async Task<ResourceForm> Edit(string id)
    {
        var record = await Find(id);
        if (!await CanEdit(record)) throw new AuthorizationException();
        return await ReadForm(record, id);
    }
    internal sealed override async Task<ResourceForm> Save(string? id, IFormCollection input, Page? page = null, IReadOnlyDictionary<string, LiveFile?>? uploads = null, IReadOnlyDictionary<string, List<LiveFile>>? multipleUploads = null)
    {
        var record = id is null ? NewModel() : await Find(id);
        if (!(id is null ? await CanCreate() : await CanEdit(record))) throw new AuthorizationException();
        var values = Fields.ToDictionary(f => f.Name, f => input[f.Name].ToString());
        var original = id is null ? await NewForm() : await ReadForm(record, id);
        foreach (var field in Fields.Where(f => f is FileUpload or Repeater && !input.ContainsKey(f.Name)))
            values[field.Name] = original.Values[field.Name];
        foreach (var field in Fields.Where(f => f.IsDisabled)) values[field.Name] = original.Values[field.Name];
        if (page is not null) await page.BeforeSave(values);
        var errors = new Dictionary<string, string>();
        var assignments = new Dictionary<PropertyInfo, object?>();
        var pendingFiles = new List<(FileUpload Field, PropertyInfo Property, LiveFile File)>();
        var postedFiles = new List<(FileUpload Field, PropertyInfo Property, IFormFile File)>();
        foreach (var field in FormSchema.Visible(values).OfType<Field>().Where(f => !f.IsDisabled))
        {
            if (field is Repeater { RelationshipName: not null } related)
            {
                if (related.Validate(values[field.Name], values) is { } problem) errors[field.Name] = problem;
                continue;
            }
            var properties = PropertyPath.Resolve(typeof(T), field.Name);
            if (properties.Length != 1 || properties[0].SetMethod?.IsPublic != true) throw new InvalidOperationException("Editable fields require direct writable model properties.");
            var value = values[field.Name];
            if (field is FileUpload upload)
            {
                var posted = input.Files.GetFiles(field.Name);
                var files = upload.IsMultiple ? multipleUploads?.GetValueOrDefault(field.Name) ?? [] : uploads?.GetValueOrDefault(field.Name) is { } one ? new List<LiveFile> { one } : [];
                List<string> retained;
                try
                {
                    retained = upload.Paths(value);
                    var existing = upload.Paths(field.ReadValue(PropertyPath.Read(record, field.Name)));
                    if (retained.Any(p => !existing.Contains(p))) { errors[field.Name] = "Upload a file; existing storage paths cannot be supplied."; continue; }
                }
                catch (Exception e) when (e is System.Text.Json.JsonException or FormatException) { errors[field.Name] = "Invalid file list."; continue; }
                if (retained.Any(string.IsNullOrWhiteSpace) || retained.Distinct().Count() != retained.Count) { errors[field.Name] = "Invalid file list."; continue; }
                var count = posted.Count + files.Count;
                if (!upload.IsMultiple && count > 1) { errors[field.Name] = "Upload a single file."; continue; }
                if (upload.IsMultiple && retained.Count + count > upload.MaximumFiles) { errors[field.Name] = $"Upload at most {upload.MaximumFiles} files."; continue; }
                foreach (var file in posted)
                    if (upload.ValidateFile(file) is { } problem) errors[field.Name] = problem;
                    else postedFiles.Add((upload, properties[0], file));
                foreach (var file in files)
                    if (upload.ValidateFile(file) is { } problem) errors[field.Name] = problem;
                    else pendingFiles.Add((upload, properties[0], file));
                if (count > 0) continue;

            }
            var error = input[field.Name].Count > 1 ? "Submit a single value." : field.Validate(value, values);
            if (error is not null) { errors[field.Name] = error; continue; }
            try { assignments.Add(properties[0], field.ConvertValue(value, properties[0].PropertyType)); }
            catch (Exception e) when (e is FormatException or OverflowException or ArgumentException or InvalidCastException or System.Text.Json.JsonException) { errors[field.Name] = $"Enter a valid value for {field.LabelText}."; }
        }
        if (errors.Count > 0) return new(id, values, errors);
        var storedFiles = new List<(FileUpload Field, string Path)>();
        try
        {
            foreach (var (field, property, file) in postedFiles)
            {
                var path = await field.Store(file); storedFiles.Add((field, path));
                if (field.IsMultiple)
                {
                    var paths = field.Paths(values[field.Name]); paths.Add(path);
                    values[field.Name] = System.Text.Json.JsonSerializer.Serialize(paths);
                    assignments[property] = field.ConvertValue(values[field.Name], property.PropertyType);
                }
                else { assignments[property] = path; values[field.Name] = path; }
            }
            foreach (var (field, property, file) in pendingFiles)
            {
                var path = await field.Store(file); storedFiles.Add((field, path));
                if (field.IsMultiple)
                {
                    var paths = field.Paths(values[field.Name]); paths.Add(path);
                    values[field.Name] = System.Text.Json.JsonSerializer.Serialize(paths);
                    assignments[property] = field.ConvertValue(values[field.Name], property.PropertyType);
                }
                else { assignments[property] = path; values[field.Name] = path; }
            }
            await DB.Connection(Connection).Transaction(async () =>
            {
                foreach (var (property, value) in assignments) property.SetValue(record, value);
                if (TenantOwnership() is { } ownership) ownership.Property.SetValue(record, ownership.Value);
                await PrepareRecord(record, id is null);
                await record.Save();
                foreach (var related in FormSchema.Visible(values).OfType<Repeater>().Where(f => f.RelationshipName is not null && !f.IsDisabled))
                    await RelationshipRepeater.Save(record, related, values[related.Name], Connection);
                await AfterRecordSaved(record, id is null);
                if (page is not null) await page.AfterSave(record);
            });
        }
        catch
        {
            foreach (var (field, path) in storedFiles) await Storage.Disk(field.DiskName).Delete(path);
            throw;
        }
        return new(Id(record), values, errors);
    }
    internal sealed override async Task<ResourceForm> ConfirmDelete(string id)
    {
        var record = await Find(id);
        if (!await CanDelete(record)) throw new AuthorizationException();
        return await ReadForm(record, id);
    }
    internal sealed override async Task Delete(string id)
    {
        var record = await Find(id);
        if (!await CanDelete(record)) throw new AuthorizationException();
        await record.Delete();
    }
    internal sealed override async Task DeleteSelected(IReadOnlyList<string> ids)
    {
        if (!ToolbarActions.Any(a => a.Kind == "delete-bulk")) throw new AuthorizationException();
        if (ids.Count is < 1 or > 100 || ids.Distinct().Count() != ids.Count) throw new ArgumentException("Select between 1 and 100 distinct records.");
        await DB.Connection(Connection).Transaction(async () =>
        {
            var records = new List<T>();
            foreach (var id in ids)
            {
                var record = await Find(id);
                if (!await CanDelete(record)) throw new AuthorizationException();
                records.Add(record);
            }
            foreach (var record in records) await record.Delete();
        });
    }
    internal sealed override async Task<IReadOnlyList<ResourceEntry>> ViewRecord(string id)
    {
        var record = await Find(id);
        if (!await CanViewRecord(record)) throw new AuthorizationException();
        return Infolist(Schema.Make()).Flatten().OfType<TextEntry>().Select(e => new ResourceEntry(e.LabelText, e.Display(record), e.IsBadge)).ToArray();
    }
    internal sealed override async Task<PanelAction> ResolveAction(string name, string id)
    {
        var action = Definition.RecordActionDefinitions.SingleOrDefault(a => a.Name == name && a.Kind == "custom") ?? throw new AuthorizationException();
        if (!await Allowed(action, await Find(id))) throw new AuthorizationException();
        return action;
    }
    internal sealed override async Task ExecuteAction(string name, string id, IReadOnlyDictionary<string, string> data)
    {
        var action = await ResolveAction(name, id);
        if (action.Handler is null) throw new InvalidOperationException("An action requires a handler.");
        var record = await Find(id);
        if (!await action.Authorization(record)) throw new AuthorizationException();
        await DB.Connection(Connection).Transaction(() => action.Handler(record, data));
    }
}
