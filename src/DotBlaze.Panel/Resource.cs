using System.Linq.Expressions;
using System.Reflection;
using Microsoft.AspNetCore.Http;

namespace DotBlaze.Panel;

public enum FieldKind { Text, Textarea, Select }

public sealed record Field(string Name, string Label, FieldKind Kind, bool Required, int MaxLength,
    IReadOnlyDictionary<string, string>? Options);
public sealed record Column(string Name, string Label, bool Sortable);
public sealed record ResourceRow(long Id, IReadOnlyList<string> Cells, bool CanEdit, bool CanDelete);
public sealed record ResourcePage(IReadOnlyList<ResourceRow> Rows, int Total, int Page, int LastPage);
public sealed record ResourceForm(long? Id, IReadOnlyDictionary<string, string> Values,
    IReadOnlyDictionary<string, string> Errors);

/// <summary>Explicitly registered resources only; all permissions deny by default.</summary>
public abstract class Resource
{
    public abstract string Slug { get; }
    public abstract string Label { get; }
    public abstract IReadOnlyList<Field> Fields { get; }
    public abstract IReadOnlyList<Column> Columns { get; }
    public virtual Task<bool> CanView() => Task.FromResult(false);
    public virtual Task<bool> CanCreate() => Task.FromResult(false);
    internal abstract Task<ResourcePage> List(string search, string sort, bool descending, int page);
    internal abstract Task<ResourceForm> Edit(long id);
    internal abstract Task<ResourceForm> Save(long? id, IFormCollection input);
    internal abstract Task<ResourceForm> ConfirmDelete(long id);
    internal abstract Task Delete(long id);
}

public abstract class Resource<T> : Resource where T : Model<T>, new()
{
    readonly List<Field> fields = [];
    readonly List<Column> columns = [];
    readonly Dictionary<string, PropertyInfo> properties = [];
    readonly Dictionary<string, Func<T, string>> readers = [];
    readonly Dictionary<string, Func<Query<T>, bool, Query<T>>> sorts = [];
    public sealed override IReadOnlyList<Field> Fields => fields;
    public sealed override IReadOnlyList<Column> Columns => columns;

    // shortcut: the MVP supports a single long key; expand when a resource needs another key type.
    protected abstract Expression<Func<T, long>> Key { get; }
    /// <summary>Must scope both lists and record lookups to data this user may access.</summary>
    protected abstract Query<T> Query();
    protected virtual Query<T> Search(Query<T> query, string term) => query;
    protected virtual T NewModel() => new();
    protected virtual Task<bool> CanEdit(T record) => Task.FromResult(false);
    protected virtual Task<bool> CanDelete(T record) => Task.FromResult(false);

    protected void AddField(Expression<Func<T, string>> property, string label, FieldKind kind = FieldKind.Text,
        bool required = false, int maxLength = 255, IReadOnlyDictionary<string, string>? options = null)
    {
        var member = Property(property);
        if (member.SetMethod?.IsPublic != true || maxLength < 1 || (kind == FieldKind.Select && options is not { Count: > 0 }))
            throw new ArgumentException("Fields need a public setter, positive maximum length, and select options.");
        properties.Add(member.Name, member);
        fields.Add(new(member.Name, label, kind, required, maxLength, options));
    }

    protected void AddColumn<TValue>(Expression<Func<T, TValue>> property, string label, bool sortable = false)
    {
        var name = Property(property).Name;
        var read = property.Compile();
        readers.Add(name, record => Convert.ToString(read(record), System.Globalization.CultureInfo.InvariantCulture) ?? "");
        columns.Add(new(name, label, sortable));
        if (sortable) sorts.Add(name, (query, desc) => desc ? query.OrderByDesc(property) : query.OrderBy(property));
    }

    static PropertyInfo Property<TValue>(Expression<Func<T, TValue>> expression) =>
        expression.Body is MemberExpression { Member: PropertyInfo property, Expression: ParameterExpression }
            ? property : throw new ArgumentException("Use a direct model property, e.g. x => x.Title.");

    internal sealed override async Task<ResourcePage> List(string search, string sort, bool descending, int page)
    {
        var query = Search(Query(), search);
        query = sorts.TryGetValue(sort, out var order) ? order(query, descending).ThenBy(Key) : query.OrderByDesc(Key);
        var results = await query.Paginate(15, page);
        var rows = new List<ResourceRow>();
        var key = Key.Compile();
        foreach (var record in results.Items)
            rows.Add(new(key(record), columns.Select(c => readers[c.Name](record)).ToArray(), await CanEdit(record), await CanDelete(record)));
        return new(rows, results.Total, page, Math.Max(1, results.LastPage));
    }

    async Task<T> Find(long id)
    {
        var key = Key;
        var predicate = Expression.Lambda<Func<T, bool>>(Expression.Equal(key.Body, Expression.Constant(id)), key.Parameters);
        return await Query().Where(predicate).FirstOrFail();
    }
    ResourceForm Form(T record, long? id) => new(id, fields.ToDictionary(f => f.Name,
        f => (string?)properties[f.Name].GetValue(record) ?? ""), new Dictionary<string, string>());

    internal sealed override async Task<ResourceForm> Edit(long id)
    {
        var record = await Find(id);
        if (!await CanEdit(record)) throw new AuthorizationException();
        return Form(record, id);
    }

    internal sealed override async Task<ResourceForm> Save(long? id, IFormCollection input)
    {
        T record;
        if (id is { } key)
        {
            record = await Find(key);
            if (!await CanEdit(record)) throw new AuthorizationException();
        }
        else
        {
            if (!await CanCreate()) throw new AuthorizationException();
            record = NewModel();
        }
        var values = new Dictionary<string, string>();
        var errors = new Dictionary<string, string>();
        foreach (var field in fields)
        {
            var value = input[field.Name].ToString();
            values[field.Name] = value;
            if (input[field.Name].Count > 1) errors[field.Name] = "Submit a single value.";
            else if (field.Required && string.IsNullOrWhiteSpace(value)) errors[field.Name] = $"{field.Label} is required.";
            else if (value.Length > field.MaxLength) errors[field.Name] = $"{field.Label} must be at most {field.MaxLength} characters.";
            else if (field.Kind == FieldKind.Select && value.Length > 0 && !field.Options!.ContainsKey(value))
                errors[field.Name] = "Choose an available option.";
        }
        if (errors.Count > 0) return new(id, values, errors);
        // Only declared form fields are writable; keys, ownership and extra submitted properties are ignored.
        foreach (var field in fields) properties[field.Name].SetValue(record, values[field.Name]);
        await record.Save();
        return new(Key.Compile()(record), values, errors);
    }

    internal sealed override async Task<ResourceForm> ConfirmDelete(long id)
    {
        var record = await Find(id);
        if (!await CanDelete(record)) throw new AuthorizationException();
        return Form(record, id);
    }
    internal sealed override async Task Delete(long id)
    {
        var record = await Find(id);
        if (!await CanDelete(record)) throw new AuthorizationException();
        await record.Delete();
    }
}
