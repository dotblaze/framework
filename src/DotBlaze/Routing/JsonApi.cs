using System.Collections;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.AspNetCore.Mvc;

namespace DotBlaze;

/// <summary>Base of <see cref="JsonApiResource{T}"/>, for a relationship whose resource can be any model.</summary>
public abstract class JsonApiResource
{
    private protected JsonApiResource() { }

    /// <summary>The resource's type; by default the plural of the class name: <c>BlogPostResource</c> gives <c>blog_posts</c>.</summary>
    public virtual string Type => Naming.Plural(Naming.Snake(GetType().Name is var name && name.EndsWith("Resource", StringComparison.Ordinal) && name.Length > 8 ? name[..^8] : name));

    internal abstract void Validate(IncludeTree includes, string path);
    internal abstract Task<List<JsonObject>> Render(JsonApiDocument document, IReadOnlyList<object> items, IncludeTree includes, bool primary);

    /// <summary>An attribute that is only computed when the client gets it: <c>new { wordCount = Lazy(() => Count(post)) }</c>.</summary>
    protected static Func<object?> Lazy(Func<object?> value) => value;
}

/// <summary>
/// Turns a model into a <see href="https://jsonapi.org">JSON:API</see> resource object, like Laravel's <c>JsonApiResource</c>:
/// relationships on request (<c>?include=author,comments.author</c>), sparse fieldsets (<c>?fields[posts]=title</c>), links, and
/// meta. From an action: <c>return new PostResource().One(post);</c>.
/// </summary>
public abstract class JsonApiResource<T> : JsonApiResource where T : Model<T>, new()
{
    /// <summary>The fields sent to the client, as an anonymous object or a dictionary. Nothing else of the model is sent.</summary>
    protected abstract object Attributes(T model);

    /// <summary>The relationships a client may ask for. Others give a 400 response.</summary>
    protected virtual void Relationships(JsonApiRelationships<T> relationships) { }

    protected virtual string Id(T model) => Convert.ToString(model.GetKey(), System.Globalization.CultureInfo.InvariantCulture)!;

    /// <summary>Links of the resource object, e.g. <c>new { self = Route.Url("posts.show", new { post = model.Id }) }</c>.</summary>
    protected virtual object? Links(T model) => null;
    protected virtual object? Meta(T model) => null;

    /// <summary>How many relationships deep a client may go: 3 allows <c>comments.author.posts</c>.</summary>
    protected internal virtual int MaxIncludeDepth => 3;

    /// <summary>A single resource, or <c>"data": null</c>.</summary>
    public JsonApiResult One(T? model) => new(this, model is null ? [] : [model], MaxIncludeDepth, single: true);
    public JsonApiResult Many(IEnumerable<T> models) => new(this, [.. models], MaxIncludeDepth, single: false);

    public JsonApiResult Page(Paginator<T> page) => Many(page.Items)
        .WithLinks(new { first = page.Url(1), last = page.Url(page.LastPage), prev = page.PreviousPageUrl, next = page.NextPageUrl })
        .WithMeta(new { page.CurrentPage, page.PerPage, page.Total, page.LastPage });
    public JsonApiResult Page(SimplePaginator<T> page) => Many(page.Items)
        .WithLinks(new { prev = page.PreviousPageUrl, next = page.NextPageUrl }).WithMeta(new { page.CurrentPage, page.PerPage });
    public JsonApiResult Page(CursorPaginator<T> page) => Many(page.Items)
        .WithLinks(new { prev = page.PreviousPageUrl, next = page.NextPageUrl }).WithMeta(new { page.PerPage });

    Dictionary<string, JsonApiRelationship<T>> Known()
    {
        var relationships = new JsonApiRelationships<T>();
        Relationships(relationships);
        return relationships.All;
    }

    internal override void Validate(IncludeTree includes, string path)
    {
        if (includes.Count == 0) return;
        var known = Known();
        foreach (var (name, children) in includes)
        {
            var full = path.Length > 0 ? $"{path}.{name}" : name;
            if (!known.TryGetValue(name, out var relationship)) throw new JsonApiIncludeException($"The relationship \"{full}\" cannot be included.");
            relationship.Resource.Validate(children, full);
        }
    }

    internal override async Task<List<JsonObject>> Render(JsonApiDocument document, IReadOnlyList<object> items, IncludeTree includes, bool primary)
    {
        var fields = document.Fields(Type);
        var objects = new List<JsonObject>();
        var models = new List<(T Model, JsonObject Object)>();
        foreach (var item in items.Cast<T>())
        {
            var id = Id(item);
            var isNew = document.Add(Type, id, primary, out var node);
            objects.Add(node);
            models.Add((item, node));
            // Reached before by another path: only its relationships can still be incomplete.
            if (!isNew) continue;
            node["type"] = Type;
            node["id"] = id;
            var attributes = new JsonObject();
            foreach (var (name, value) in document.Values(Attributes(item)))
                if (fields is null || fields.Contains(name)) attributes[name] = document.Node(value is Func<object?> lazy ? lazy() : value);
            if (attributes.Count > 0) node["attributes"] = attributes;
            if (Links(item) is { } links) node["links"] = document.Object(links);
            if (Meta(item) is { } meta) node["meta"] = document.Object(meta);
        }

        var known = includes.Count > 0 ? Known() : [];
        foreach (var (name, children) in includes)
        {
            var relationship = known[name];
            await RelationLoader.Load(models.ConvertAll(m => m.Model), relationship.Navigation);
            var related = models.ConvertAll(m => (m.Object, Items: relationship.Read(m.Model)));
            var rendered = await relationship.Resource.Render(document, [.. related.SelectMany(r => r.Items)], children, primary: false);
            var next = 0;
            foreach (var (node, related1) in related)
            {
                var identifiers = new JsonArray();
                foreach (var _ in related1)
                {
                    var target = rendered[next++];
                    identifiers.Add(new JsonObject { ["type"] = target["type"]!.DeepClone(), ["id"] = target["id"]!.DeepClone() });
                }
                if (node["relationships"] is not JsonObject relationships) node["relationships"] = relationships = [];
                JsonNode? data = relationship.Many ? identifiers : identifiers.Count > 0 ? identifiers[0]!.DeepClone() : null;
                relationships[name] = new JsonObject { ["data"] = data };
            }
        }
        return objects;
    }
}

/// <summary>Collects what <see cref="JsonApiResource{T}.Relationships"/> allows.</summary>
public sealed class JsonApiRelationships<T> where T : Model<T>, new()
{
    internal Dictionary<string, JsonApiRelationship<T>> All { get; } = [];

    /// <summary>A relationship to one model: <c>One(p => p.User, new UserResource(), name: "author")</c>.</summary>
    /// <param name="navigation">The model's relationship property.</param>
    /// <param name="resource">How the related model is shown.</param>
    /// <param name="name">The name for clients; by default the property's name in camelCase.</param>
    /// <param name="when">Hide the related model (as <c>null</c>) when this is false.</param>
    public JsonApiRelationships<T> One<TRelated>(Expression<Func<T, TRelated?>> navigation, JsonApiResource<TRelated> resource, string? name = null, Func<TRelated, bool>? when = null)
        where TRelated : Model<TRelated>, new()
    {
        var property = Member(navigation);
        return Add(name, new(property.Name, resource, false, model => property.GetValue(model) is TRelated related && when?.Invoke(related) != false ? [related] : []));
    }

    /// <summary>A relationship to several models: <c>Many(p => p.Comments, new CommentResource(), when: c => c.IsPublic)</c>.</summary>
    /// <param name="navigation">The model's relationship property.</param>
    /// <param name="resource">How the related models are shown.</param>
    /// <param name="name">The name for clients; by default the property's name in camelCase.</param>
    /// <param name="when">Leave out the related models for which this is false.</param>
    public JsonApiRelationships<T> Many<TRelated>(Expression<Func<T, IEnumerable<TRelated>?>> navigation, JsonApiResource<TRelated> resource, string? name = null, Func<TRelated, bool>? when = null)
        where TRelated : Model<TRelated>, new()
    {
        var property = Member(navigation);
        return Add(name, new(property.Name, resource, true,
            model => [.. ((IEnumerable?)property.GetValue(model) ?? Array.Empty<TRelated>()).Cast<TRelated>().Where(r => when?.Invoke(r) != false)]));
    }

    JsonApiRelationships<T> Add(string? name, JsonApiRelationship<T> relationship)
    {
        All.Add(name ?? JsonNamingPolicy.CamelCase.ConvertName(relationship.Navigation), relationship);
        return this;
    }

    static System.Reflection.PropertyInfo Member(LambdaExpression navigation)
    {
        var body = navigation.Body is UnaryExpression { NodeType: ExpressionType.Convert } convert ? convert.Operand : navigation.Body;
        return body is MemberExpression { Member: System.Reflection.PropertyInfo property, Expression: ParameterExpression } ? property
            : throw new ArgumentException($"Use a relationship property of {typeof(T).Name}, such as x => x.User.", nameof(navigation));
    }
}

internal sealed record JsonApiRelationship<T>(string Navigation, JsonApiResource Resource, bool Many, Func<T, List<object>> Read);

/// <summary>"author,comments.author" as a tree of names.</summary>
internal sealed class IncludeTree : Dictionary<string, IncludeTree>
{
    public int Depth => Count == 0 ? 0 : 1 + Values.Max(v => v.Depth);

    public void Add(string paths)
    {
        foreach (var path in paths.Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var node = this;
            foreach (var name in path.Split('.'))
            {
                if (!node.TryGetValue(name, out var child)) node[name] = child = [];
                node = child;
            }
        }
    }
}

internal sealed class JsonApiIncludeException(string message) : Exception(message);

/// <summary>The resource objects of one response: each (type, id) appears once.</summary>
internal sealed class JsonApiDocument(IQueryCollection? query)
{
    static readonly JsonSerializerOptions Json = new(ModelJson.Options) { DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.Never };
    readonly Dictionary<(string, string), JsonObject> known = [];
    readonly Dictionary<string, HashSet<string>?> fields = [];
    public List<JsonObject> Included { get; } = [];

    /// <summary>False if the object is already in the document.</summary>
    public bool Add(string type, string id, bool primary, out JsonObject node)
    {
        if (known.TryGetValue((type, id), out node!)) return false;
        known[(type, id)] = node = [];
        if (!primary) Included.Add(node);
        return true;
    }

    /// <summary>The names in <c>?fields[type]=a,b</c>, or null for all of them.</summary>
    public HashSet<string>? Fields(string type)
    {
        if (fields.TryGetValue(type, out var names)) return names;
        return fields[type] = query is not null && query.TryGetValue($"fields[{type}]", out var value)
            ? [.. value.ToString().Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)] : null;
    }

    // Property names follow the application's JSON (camelCase); dictionary keys are used as they are.
    public IEnumerable<(string Name, object? Value)> Values(object values) => Naming.ToDictionary(values)
        .Select(v => (values is IDictionary ? v.Key : JsonNamingPolicy.CamelCase.ConvertName(v.Key), v.Value));
    public JsonNode? Node(object? value) => value is null ? null : JsonSerializer.SerializeToNode(value, value.GetType(), Json);
    public JsonObject Object(object values)
    {
        var result = new JsonObject();
        foreach (var (name, value) in Values(values)) result[name] = Node(value);
        return result;
    }
}

/// <summary>Loads a relationship for many models with one query instead of one per model.</summary>
internal static class RelationLoader
{
    public static async Task Load<T>(List<T> models, string navigation) where T : Model<T>, new()
    {
        var db = Model<T>.Db;
        var type = db.Model.FindEntityType(typeof(T))!;
        var property = typeof(T).GetProperty(navigation)!;
        if (type.FindNavigation(navigation) is null && type.FindSkipNavigation(navigation) is null)
            throw new InvalidOperationException($"{typeof(T).Name}.{navigation} is not a relationship.");
        bool Loaded(T model)
        {
            var entry = db.Entry(model);
            return entry.State == EntityState.Detached
                ? property.GetValue(model) is { } value && (value is not IEnumerable list || list.Cast<object>().Any())
                : entry.Navigation(navigation).IsLoaded;
        }
        var missing = models.Distinct().Where(m => !Loaded(m)).ToList();
        if (missing.Count == 0) return;

        var key = type.FindPrimaryKey()!.Properties.Single();
        foreach (var chunk in missing.Chunk(500))
        {
            var keys = Array.CreateInstance(key.ClrType, chunk.Length);
            for (var i = 0; i < chunk.Length; i++) keys.SetValue(chunk[i].GetKey(), i);
            var row = Expression.Parameter(typeof(T));
            var contains = Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [key.ClrType], Expression.Constant(keys), Expression.Property(row, key.PropertyInfo!));
            // The models are known already, so no scope may hide them (a soft-deleted model, say). Scopes of the related model apply.
            var found = await Model<T>.Query().WithoutGlobalScopes().Where(Expression.Lambda<Func<T, bool>>(contains, row)).With(navigation).Get();
            var byKey = found.ToDictionary(m => m.GetKey()!);
            // Tracked models were filled in by EF Core; for the others, take the value from the copy.
            foreach (var model in chunk)
                if (byKey.TryGetValue(model.GetKey()!, out var copy) && !ReferenceEquals(copy, model)) property.SetValue(model, property.GetValue(copy));
        }
    }
}

/// <summary>A JSON:API response, made by <see cref="JsonApiResource{T}"/>.</summary>
public sealed class JsonApiResult : IActionResult
{
    public const string ContentType = "application/vnd.api+json";
    readonly JsonApiResource resource;
    readonly IReadOnlyList<object> items;
    readonly int maxDepth;
    readonly bool single;
    readonly List<string> always = [];
    object? links, meta;
    int status = 200;
    bool ignoreQuery;

    internal JsonApiResult(JsonApiResource resource, IReadOnlyList<object> items, int maxDepth, bool single) =>
        (this.resource, this.items, this.maxDepth, this.single) = (resource, items, maxDepth, single);

    /// <summary>Include relationships whether or not the client asks for them: <c>.Include("author", "comments.author")</c>.</summary>
    public JsonApiResult Include(params string[] paths) { always.AddRange(paths); return this; }
    /// <summary>Do not look at <c>include</c> and <c>fields</c> in the query string.</summary>
    public JsonApiResult IgnoreQuery() { ignoreQuery = true; return this; }
    /// <summary>Top-level links.</summary>
    public JsonApiResult WithLinks(object values) { links = values; return this; }
    /// <summary>Top-level meta information.</summary>
    public JsonApiResult WithMeta(object values) { meta = values; return this; }
    /// <summary>The HTTP status, e.g. 201 for a new resource.</summary>
    public JsonApiResult Status(int code) { status = code; return this; }

    public async Task ExecuteResultAsync(ActionContext context)
    {
        var http = context.HttpContext;
        var query = ignoreQuery ? null : http.Request.Query;
        JsonObject body;
        try { body = await Build(query); }
        catch (JsonApiIncludeException e)
        {
            await Write(http, 400, new JsonObject
            {
                ["errors"] = new JsonArray(new JsonObject
                {
                    ["status"] = "400", ["title"] = "Invalid include", ["detail"] = e.Message, ["source"] = new JsonObject { ["parameter"] = "include" },
                }),
            });
            return;
        }
        await Write(http, status, body);
    }

    async Task<JsonObject> Build(IQueryCollection? query)
    {
        var includes = new IncludeTree();
        includes.Add(query?["include"].ToString() ?? "");
        if (includes.Depth > maxDepth) throw new JsonApiIncludeException($"Relationships can be included up to {maxDepth} levels deep.");
        foreach (var path in always) includes.Add(path);
        resource.Validate(includes, "");

        var document = new JsonApiDocument(query);
        var objects = await resource.Render(document, items, includes, primary: true);
        // The same model twice in the list would be the same JSON node, which can only have one parent.
        var data = objects.Distinct().ToArray();
        var body = new JsonObject { ["data"] = single ? data.FirstOrDefault() : new JsonArray(data) };
        if (document.Included.Count > 0) body["included"] = new JsonArray([.. document.Included]);
        if (links is not null) body["links"] = document.Object(links);
        if (meta is not null) body["meta"] = document.Object(meta);
        return body;
    }

    static Task Write(HttpContext http, int status, JsonObject body)
    {
        http.Response.StatusCode = status;
        http.Response.ContentType = ContentType;
        return http.Response.WriteAsync(body.ToJsonString(ModelJson.Options), http.RequestAborted);
    }
}
