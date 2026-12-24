using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DotBlaze;

/// <summary>Fluent query builder for models, wrapping an EF IQueryable.</summary>
public sealed partial class Query<T> where T : Model<T>, new()
{
    readonly DotBlazeDbContext db;
    readonly IQueryable<T> source;
    HashSet<string> ignoredScopes = [];

    internal Query(DotBlazeDbContext db) : this(db, db.Set<T>()) { }
    internal Query(DotBlazeDbContext db, IQueryable<T> source) { this.db = db; this.source = source; }

    Query<T> With(IQueryable<T> next) => new(db, next) { aggregates = new(aggregates), defaults = new(defaults), ignoredScopes = new(ignoredScopes), rowLock = rowLock };

    public Query<T> Where(Expression<Func<T, bool>> predicate) => With(source.Where(predicate));
    public Query<T> OrderBy<TKey>(Expression<Func<T, TKey>> key) => With(source.OrderBy(key));
    public Query<T> OrderByDesc<TKey>(Expression<Func<T, TKey>> key) => With(source.OrderByDescending(key));
    public Query<T> ThenBy<TKey>(Expression<Func<T, TKey>> key) => With(((IOrderedQueryable<T>)source).ThenBy(key));
    public Query<T> ThenByDesc<TKey>(Expression<Func<T, TKey>> key) => With(((IOrderedQueryable<T>)source).ThenByDescending(key));
    public Query<T> Skip(int count) => With(source.Skip(count));
    public Query<T> Take(int count) => With(source.Take(count));
    public Query<T> With<TProperty>(Expression<Func<T, TProperty>> navigation) => With(source.Include(navigation));
    /// <summary>Nested relation path, e.g. "Posts.Comments".</summary>
    public Query<T> With(string navigationPath) => With(source.Include(navigationPath));
    public Query<T> Scope(Func<Query<T>, Query<T>> scope) => scope(this);
    /// <summary>No change tracking: faster for large read-only queries.</summary>
    public Query<T> AsNoTracking() => With(source.AsNoTracking());
    /// <summary>
    /// Read from the write server, when the connection has separate read servers: they can be a moment behind.
    /// </summary>
    public Query<T> OnWriteConnection() => With(source.TagWith(ReadReplicaRouting.WriteTag));
    public Query<T> WithTrashed() => WithoutGlobalScope("SoftDeletes");
    public Query<T> WithoutGlobalScope(string name)
    {
        var ignored = new HashSet<string>(ignoredScopes) { ModelScope.Name(typeof(T), name) };
        var query = With(source.IgnoreQueryFilters(ignored.ToArray()));
        query.ignoredScopes = ignored;
        return query;
    }
    public Query<T> WithoutGlobalScopes()
    {
        var query = WithTrashed();
        if (db.Config.Scopes.TryGetValue(typeof(T), out var scopes))
            foreach (var name in scopes.Keys) query = query.WithoutGlobalScope(name);
        return query;
    }

    public Query<T> OnlyTrashed()
    {
        if (!typeof(ISoftDeletes).IsAssignableFrom(typeof(T))) throw new InvalidOperationException($"{typeof(T).Name} does not use ISoftDeletes.");
        var p = Expression.Parameter(typeof(T), "m");
        var trashed = Expression.Lambda<Func<T, bool>>(Expression.NotEqual(
            Expression.Property(p, nameof(ISoftDeletes.DeletedAt)), Expression.Constant(null, typeof(DateTime?))), p);
        return WithTrashed().Where(trashed);
    }

    public async Task<Collection<T>> Get() => new(await Materialize(source));
    public async Task<T?> First() => (await Materialize(source.Take(1))).FirstOrDefault();
    public async Task<T> FirstOrFail() => await First() ?? throw new ModelNotFoundException(typeof(T), null);
    public Task<int> Count() => source.CountAsync();
    public Task<bool> Exists() => source.AnyAsync();
    public async Task<Collection<TResult>> Pluck<TResult>(Expression<Func<T, TResult>> selector) => new(await source.Select(selector).ToListAsync());

    public Task<T?> Find(object id) => Where(KeyEquals(id)).First();
    public async Task<T> FindOrFail(object id) => await Find(id) ?? throw new ModelNotFoundException(typeof(T), id);

    public async Task<Paginator<T>> Paginate(int perPage = 15, int? page = null)
    {
        var current = Math.Max(1, page ?? Pages.CurrentFromRequest());
        var total = await source.CountAsync();
        var items = await Materialize(source.Skip((current - 1) * perPage).Take(perPage));
        return new Paginator<T>(new Collection<T>(items), total, perPage, current);
    }

    /// <summary>Like <see cref="Paginate"/> without counting the rows: only "previous" and "next" (one query).</summary>
    public async Task<SimplePaginator<T>> SimplePaginate(int perPage = 15, int? page = null)
    {
        var current = Math.Max(1, page ?? Pages.CurrentFromRequest());
        var items = await Materialize(source.Skip((current - 1) * perPage).Take(perPage + 1));
        return new SimplePaginator<T>(new Collection<T>(items.Take(perPage)), perPage, current, items.Count > perPage);
    }

    /// <summary>
    /// Cursor pagination ordered by a unique column (default ascending): each page continues after the previous page's
    /// last value instead of skipping rows, so it stays fast and stable on large tables. The cursor comes from the
    /// <c>cursor</c> query string parameter unless given.
    /// </summary>
    public async Task<CursorPaginator<T>> CursorPaginate<TKey>(Expression<Func<T, TKey>> orderBy, int perPage = 15, string? cursor = null, bool descending = false)
    {
        var compiled = orderBy.Compile();
        var current = DotBlaze.Cursor.Decode<TKey>(cursor ?? Pages.QueryValue("cursor"));
        var backwards = current?.Previous == true;
        var query = source;
        if (current is not null)
        {
            var after = descending != backwards;   // rows "after" the cursor in the requested direction are smaller
            query = query.Where(Compare(orderBy, current.Value, after ? ExpressionType.LessThan : ExpressionType.GreaterThan));
        }
        query = descending != backwards ? query.OrderByDescending(orderBy) : query.OrderBy(orderBy);
        var items = await Materialize(query.Take(perPage + 1));
        var more = items.Count > perPage;
        if (more) items.RemoveAt(items.Count - 1);
        if (backwards) items.Reverse();

        string? next = null, previous = null;
        if (items.Count > 0)
        {
            if (backwards || more) next = DotBlaze.Cursor.Encode(compiled(items[^1]), previous: false);
            if (current is not null && (!backwards || more)) previous = DotBlaze.Cursor.Encode(compiled(items[0]), previous: true);
        }
        return new CursorPaginator<T>(new Collection<T>(items), perPage, next, previous);
    }

    static Expression<Func<T, bool>> Compare<TKey>(Expression<Func<T, TKey>> key, TKey value, ExpressionType comparison)
    {
        var holder = Expression.Convert(Expression.Property(Expression.Constant(new Box(value)), nameof(Box.Value)), typeof(TKey));
        System.Linq.Expressions.Expression left = key.Body, right = holder;
        if (typeof(TKey) == typeof(string))
        {
            left = Expression.Call(typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!, key.Body, holder);
            right = Expression.Constant(0);
        }
        return Expression.Lambda<Func<T, bool>>(Expression.MakeBinary(comparison, left, right), key.Parameters);
    }

    // ---- bulk operations (no model events, like Laravel's query update/delete) ----

    /// <summary>
    /// Update every matching row in one statement: <c>Post.Where(p => p.UserId == 1).Update(new { Published = true })</c>.
    /// Sets <c>UpdatedAt</c> too when the model has it. Model events, casts that run on save (<c>Hashed</c>), and
    /// mass-assignment rules do not apply.
    /// </summary>
    public Task<int> Update(object values)
    {
        var data = Naming.ToDictionary(values);
        var props = typeof(T).GetProperties(BindingFlags.Public | BindingFlags.Instance).Where(p => p.SetMethod is not null).ToList();
        var assignments = new List<(PropertyInfo Property, object? Value)>();
        foreach (var (name, value) in data)
        {
            var prop = props.FirstOrDefault(p => Naming.Normalize(p.Name) == Naming.Normalize(name))
                ?? throw new ArgumentException($"{typeof(T).Name} has no property '{name}'.");
            assignments.Add((prop, Values.To(value, prop.PropertyType)));
        }
        if (props.FirstOrDefault(p => p.Name == "UpdatedAt" && (p.PropertyType == typeof(DateTime) || p.PropertyType == typeof(DateTime?))) is { } updated
            && assignments.All(a => a.Property != updated))
            assignments.Add((updated, Date.UtcNow.UtcDateTime));

        return Bulk(source.ExecuteUpdateAsync(setters =>
        {
            foreach (var (prop, value) in assignments)
            {
                var p = Expression.Parameter(typeof(T), "m");
                var selector = Expression.Lambda(Expression.Property(p, prop), p);
                SetValue.MakeGenericMethod(prop.PropertyType).Invoke(setters, [selector, value]);
            }
        }));
    }

    // A bulk statement bypasses EF's change tracker: forget unchanged tracked models of this type, so the next
    // query reads the new values instead of returning the cached instances.
    async Task<int> Bulk(Task<int> statement)
    {
        var count = await statement;
        foreach (var entry in db.ChangeTracker.Entries<T>().Where(e => e.State == EntityState.Unchanged).ToList())
            entry.State = EntityState.Detached;
        return count;
    }

    /// <summary>Add to a numeric column of every matching row: <c>Post.Where(...).Increment(p => p.Views)</c>.</summary>
    public Task<int> Increment<TNumber>(Expression<Func<T, TNumber>> column, TNumber? amount = null) where TNumber : struct, System.Numerics.INumber<TNumber>
    {
        var by = Expression.Constant(amount ?? TNumber.One, typeof(TNumber));
        var value = Expression.Lambda<Func<T, TNumber>>(Expression.Add(column.Body, by), column.Parameters);
        return Bulk(source.ExecuteUpdateAsync(setters => setters.SetProperty(column, value)));
    }

    public Task<int> Decrement<TNumber>(Expression<Func<T, TNumber>> column, TNumber? amount = null) where TNumber : struct, System.Numerics.INumber<TNumber> =>
        Increment(column, -(amount ?? TNumber.One));

    /// <summary>Delete every matching row in one statement; for <see cref="ISoftDeletes"/> models, sets <c>DeletedAt</c>.</summary>
    public Task<int> Delete() =>
        typeof(ISoftDeletes).IsAssignableFrom(typeof(T)) ? Update(new Dictionary<string, object?> { ["DeletedAt"] = Date.UtcNow.UtcDateTime }) : Bulk(source.ExecuteDeleteAsync());

    /// <summary>Delete every matching row for good, also for soft-deleting models (combine with <see cref="WithTrashed"/>).</summary>
    public Task<int> ForceDelete() => Bulk(source.ExecuteDeleteAsync());

    /// <summary>Restore soft-deleted rows: <c>Post.OnlyTrashed().Where(...).Restore()</c>.</summary>
    public Task<int> Restore() => Update(new Dictionary<string, object?> { ["DeletedAt"] = null });

    static readonly MethodInfo SetValue = typeof(Microsoft.EntityFrameworkCore.Query.UpdateSettersBuilder<T>).GetMethods()
        .Single(m => m.Name == "SetProperty" && m.GetParameters()[1].ParameterType.IsGenericParameter);

    public IQueryable<T> AsQueryable() => source;

    Expression<Func<T, bool>> KeyEquals(object id)
    {
        var key = db.Model.FindEntityType(typeof(T))!.FindPrimaryKey()!.Properties[0];
        var p = Expression.Parameter(typeof(T), "m");
        var value = Values.To(id, key.ClrType);
        // A parameter (not a constant) so EF uses query parameters and caches the query plan.
        var holder = Expression.Property(Expression.Constant(new Box(value)), nameof(Box.Value));
        return Expression.Lambda<Func<T, bool>>(
            Expression.Equal(Expression.Property(p, key.PropertyInfo!), Expression.Convert(holder, key.ClrType)), p);
    }

    sealed record Box(object? Value);
}

public sealed record Paginator<T>(Collection<T> Items, int Total, int PerPage, int CurrentPage)
{
    public int LastPage => Math.Max(1, (int)Math.Ceiling(Total / (double)PerPage));
    public bool HasMorePages => CurrentPage < LastPage;
    public bool OnFirstPage => CurrentPage <= 1;
    public int? FirstItem => Items.Count == 0 ? null : (CurrentPage - 1) * PerPage + 1;
    public int? LastItem => Items.Count == 0 ? null : FirstItem + Items.Count - 1;

    /// <summary>URL of a given page, keeping the current request's query string.</summary>
    public string Url(int page) => Pages.Url("page", page.ToString());
    public string? PreviousPageUrl => OnFirstPage ? null : Url(CurrentPage - 1);
    public string? NextPageUrl => HasMorePages ? Url(CurrentPage + 1) : null;

    /// <summary>Tailwind-styled page links (previous, numbers, next), like Laravel's <c>$paginator->links()</c>.</summary>
    public Microsoft.AspNetCore.Html.IHtmlContent Links(int onEachSide = 2)
    {
        if (LastPage <= 1) return Microsoft.AspNetCore.Html.HtmlString.Empty;
        var pages = new List<int?>();
        for (var p = 1; p <= LastPage; p++)
        {
            if (p == 1 || p == LastPage || Math.Abs(p - CurrentPage) <= onEachSide) pages.Add(p);
            else if (pages[^1] is not null) pages.Add(null);   // "..."
        }
        return Pages.Links(PreviousPageUrl, NextPageUrl, pages.Select(p => p is { } n ? (n.ToString(), n == CurrentPage ? null : Url(n), n == CurrentPage) : ("&hellip;", null, false)));
    }
}

/// <summary>A page without a total (<c>SimplePaginate</c>): previous and next only.</summary>
public sealed record SimplePaginator<T>(Collection<T> Items, int PerPage, int CurrentPage, bool HasMorePages)
{
    public bool OnFirstPage => CurrentPage <= 1;
    public string Url(int page) => Pages.Url("page", page.ToString());
    public string? PreviousPageUrl => OnFirstPage ? null : Url(CurrentPage - 1);
    public string? NextPageUrl => HasMorePages ? Url(CurrentPage + 1) : null;
    public Microsoft.AspNetCore.Html.IHtmlContent Links() =>
        OnFirstPage && !HasMorePages ? Microsoft.AspNetCore.Html.HtmlString.Empty : Pages.Links(PreviousPageUrl, NextPageUrl, []);
}

/// <summary>A page of <c>CursorPaginate</c>: opaque cursors for the next and previous page.</summary>
public sealed record CursorPaginator<T>(Collection<T> Items, int PerPage, string? NextCursor, string? PreviousCursor)
{
    public bool HasMorePages => NextCursor is not null;
    public bool OnFirstPage => PreviousCursor is null;
    public string? NextPageUrl => NextCursor is null ? null : Pages.Url("cursor", NextCursor);
    public string? PreviousPageUrl => PreviousCursor is null ? null : Pages.Url("cursor", PreviousCursor);
    public Microsoft.AspNetCore.Html.IHtmlContent Links() =>
        NextCursor is null && PreviousCursor is null ? Microsoft.AspNetCore.Html.HtmlString.Empty : Pages.Links(PreviousPageUrl, NextPageUrl, []);
}

internal static class Pages
{
    static HttpRequest? Request => ServiceScope.TryCurrent?.GetService<IHttpContextAccessor>()?.HttpContext?.Request;

    public static string? QueryValue(string name) => Request?.Query[name] is { Count: > 0 } v ? v.ToString() : null;

    public static int CurrentFromRequest() => int.TryParse(QueryValue("page"), out var page) ? page : 1;

    /// <summary>The current URL with one query string value replaced.</summary>
    public static string Url(string name, string value)
    {
        var request = Request;
        if (request is null) return $"?{name}={Uri.EscapeDataString(value)}";
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.QueryString.Value);
        query.Remove("page");
        query.Remove("cursor");
        query[name] = value;
        return request.PathBase + request.Path + QueryString.Create(query.SelectMany(kv => kv.Value.Select(v => KeyValuePair.Create(kv.Key, v))));
    }

    public static Microsoft.AspNetCore.Html.IHtmlContent Links(string? previous, string? next, IEnumerable<(string Label, string? Url, bool Active)> pages)
    {
        static string E(string s) => System.Net.WebUtility.HtmlEncode(s);
        const string link = "px-3 py-1 rounded border border-gray-300 hover:bg-gray-100";
        const string muted = "px-3 py-1 rounded border border-gray-200 text-gray-400";
        var sb = new StringBuilder("<nav role=\"navigation\" aria-label=\"Pagination\" class=\"flex items-center gap-1 text-sm\">");
        sb.Append(previous is null ? $"<span class=\"{muted}\">&laquo; Previous</span>" : $"<a href=\"{E(previous)}\" rel=\"prev\" class=\"{link}\">&laquo; Previous</a>");
        foreach (var (label, url, active) in pages)
        {
            if (active) sb.Append($"<span aria-current=\"page\" class=\"px-3 py-1 rounded border border-gray-800 bg-gray-800 text-white\">{label}</span>");
            else if (url is null) sb.Append($"<span class=\"px-2 text-gray-400\">{label}</span>");
            else sb.Append($"<a href=\"{E(url)}\" class=\"{link}\">{label}</a>");
        }
        sb.Append(next is null ? $"<span class=\"{muted}\">Next &raquo;</span>" : $"<a href=\"{E(next)}\" rel=\"next\" class=\"{link}\">Next &raquo;</a>");
        return new Microsoft.AspNetCore.Html.HtmlString(sb.Append("</nav>").ToString());
    }
}

internal sealed record Cursor<TKey>(TKey Value, bool Previous);

internal static class Cursor
{
    public static string Encode<TKey>(TKey value, bool previous) =>
        Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlEncode(JsonSerializer.SerializeToUtf8Bytes(new { v = value, p = previous }));

    public static Cursor<TKey>? Decode<TKey>(string? cursor)
    {
        if (string.IsNullOrEmpty(cursor)) return null;
        try
        {
            var json = JsonDocument.Parse(Microsoft.AspNetCore.WebUtilities.WebEncoders.Base64UrlDecode(cursor)).RootElement;
            return new Cursor<TKey>(json.GetProperty("v").Deserialize<TKey>()!, json.GetProperty("p").GetBoolean());
        }
        catch (Exception e) when (e is FormatException or JsonException or KeyNotFoundException or InvalidOperationException)
        {
            return null;   // a damaged cursor shows the first page
        }
    }
}

/// <summary>Model JSON serialization: honors [Hidden], [Visible], [Appends]; ignores relation cycles.</summary>
public static class ModelJson
{
    public static JsonSerializerOptions Options { get; } = Configure(new JsonSerializerOptions(JsonSerializerDefaults.Web));

    public static JsonSerializerOptions Configure(JsonSerializerOptions options)
    {
        options.ReferenceHandler = ReferenceHandler.IgnoreCycles;
        options.TypeInfoResolver = (options.TypeInfoResolver ?? new DefaultJsonTypeInfoResolver()).WithAddedModifier(Modify);
        return options;
    }

    static void Modify(JsonTypeInfo info)
    {
        if (info.Kind != JsonTypeInfoKind.Object || !IsModel(info.Type)) return;

        var anyVisible = info.Properties.Any(p => Attr<VisibleAttribute>(p));
        foreach (var p in info.Properties)
        {
            if (p.Get is not { } get || p.IsExtensionData) continue;
            var name = (p.AttributeProvider as PropertyInfo)?.Name ?? p.Name;
            var computed = p.AttributeProvider is PropertyInfo { SetMethod: null };
            bool Included(object model) => ModelState.Of(model).Includes(name, Attr<HiddenAttribute>(p), Attr<VisibleAttribute>(p), anyVisible, computed, Attr<AppendsAttribute>(p));
            var previous = p.ShouldSerialize;
            // A hidden value-type property (e.g. a [Hidden] bool) must still read as its type's default, not null.
            var fallback = p.PropertyType.IsValueType && Nullable.GetUnderlyingType(p.PropertyType) is null ? Activator.CreateInstance(p.PropertyType) : null;
            p.Get = model => Included(model) ? get(model) : fallback;
            p.ShouldSerialize = (model, value) => Included(model) && (previous?.Invoke(model, value) ?? true);
        }
        var extras = info.CreateJsonPropertyInfo(typeof(Dictionary<string, object?>), "__model_attributes");
        extras.IsExtensionData = true;
        extras.Get = model => ModelState.Of(model).Extras
            .Where(p => ModelState.Of(model).Includes(p.Key, false, false, anyVisible, false, false))
            .ToDictionary(p => info.Options.PropertyNamingPolicy?.ConvertName(p.Key) ?? p.Key, p => p.Value);
        info.Properties.Add(extras);
    }

    static bool Attr<TAttr>(JsonPropertyInfo p) where TAttr : Attribute =>
        p.AttributeProvider?.IsDefined(typeof(TAttr), true) == true;

    internal static bool IsModel(Type type)
    {
        for (var b = type.BaseType; b is not null; b = b.BaseType)
            if (b.IsGenericType && b.GetGenericTypeDefinition() == typeof(Model<>)) return true;
        return false;
    }
}
