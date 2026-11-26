using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace DotBlaze;

/// <summary>Fluent query builder for models, wrapping an EF IQueryable.</summary>
public sealed class Query<T> where T : Model<T>, new()
{
    readonly DotBlazeDbContext db;
    readonly IQueryable<T> source;

    internal Query(DotBlazeDbContext db) : this(db, db.Set<T>()) { }
    Query(DotBlazeDbContext db, IQueryable<T> source) { this.db = db; this.source = source; }

    Query<T> With(IQueryable<T> next) => new(db, next);

    public Query<T> Where(Expression<Func<T, bool>> predicate) => With(source.Where(predicate));
    public Query<T> OrderBy<TKey>(Expression<Func<T, TKey>> key) => With(source.OrderBy(key));
    public Query<T> OrderByDesc<TKey>(Expression<Func<T, TKey>> key) => With(source.OrderByDescending(key));
    public Query<T> Skip(int count) => With(source.Skip(count));
    public Query<T> Take(int count) => With(source.Take(count));
    public Query<T> With<TProperty>(Expression<Func<T, TProperty>> navigation) => With(source.Include(navigation));
    /// <summary>Nested relation path, e.g. "Posts.Comments".</summary>
    public Query<T> With(string navigationPath) => With(source.Include(navigationPath));
    public Query<T> Scope(Func<Query<T>, Query<T>> scope) => scope(this);
    /// <summary>No change tracking: faster for large read-only queries.</summary>
    public Query<T> AsNoTracking() => With(source.AsNoTracking());
    public Query<T> WithTrashed() => With(source.IgnoreQueryFilters());

    public Query<T> OnlyTrashed()
    {
        if (!typeof(ISoftDeletes).IsAssignableFrom(typeof(T))) throw new InvalidOperationException($"{typeof(T).Name} does not use ISoftDeletes.");
        var p = Expression.Parameter(typeof(T), "m");
        var trashed = Expression.Lambda<Func<T, bool>>(Expression.NotEqual(
            Expression.Property(p, nameof(ISoftDeletes.DeletedAt)), Expression.Constant(null, typeof(DateTime?))), p);
        return With(source.IgnoreQueryFilters().Where(trashed));
    }

    public async Task<Collection<T>> Get() => new(await source.ToListAsync());
    public Task<T?> First() => source.FirstOrDefaultAsync();
    public async Task<T> FirstOrFail() => await source.FirstOrDefaultAsync() ?? throw new ModelNotFoundException(typeof(T), null);
    public Task<int> Count() => source.CountAsync();
    public Task<bool> Exists() => source.AnyAsync();
    public async Task<Collection<TResult>> Pluck<TResult>(Expression<Func<T, TResult>> selector) => new(await source.Select(selector).ToListAsync());

    public Task<T?> Find(object id) => source.FirstOrDefaultAsync(KeyEquals(id));
    public async Task<T> FindOrFail(object id) => await Find(id) ?? throw new ModelNotFoundException(typeof(T), id);

    public async Task<Paginator<T>> Paginate(int perPage = 15, int? page = null)
    {
        var current = Math.Max(1, page ?? CurrentPageFromRequest());
        var total = await source.CountAsync();
        var items = await source.Skip((current - 1) * perPage).Take(perPage).ToListAsync();
        return new Paginator<T>(new Collection<T>(items), total, perPage, current);
    }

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

    static int CurrentPageFromRequest()
    {
        var context = ServiceScope.TryCurrent?.GetService<IHttpContextAccessor>()?.HttpContext;
        return int.TryParse(context?.Request.Query["page"], out var page) ? page : 1;
    }
}

public sealed record Paginator<T>(Collection<T> Items, int Total, int PerPage, int CurrentPage)
{
    public int LastPage => Math.Max(1, (int)Math.Ceiling(Total / (double)PerPage));
    public bool HasMorePages => CurrentPage < LastPage;
    public bool OnFirstPage => CurrentPage <= 1;

    /// <summary>URL of a given page, keeping the current request's query string.</summary>
    public string Url(int page)
    {
        var request = ServiceScope.TryCurrent?.GetService<IHttpContextAccessor>()?.HttpContext?.Request;
        if (request is null) return $"?page={page}";
        var query = Microsoft.AspNetCore.WebUtilities.QueryHelpers.ParseQuery(request.QueryString.Value);
        query["page"] = page.ToString();
        return request.Path + QueryString.Create(query.SelectMany(kv => kv.Value.Select(v => KeyValuePair.Create(kv.Key, v))));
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
        for (var i = info.Properties.Count - 1; i >= 0; i--)
        {
            var p = info.Properties[i];
            var computed = p.AttributeProvider is PropertyInfo { SetMethod: null };
            if (Attr<HiddenAttribute>(p) || (anyVisible && !Attr<VisibleAttribute>(p)) || (computed && !Attr<AppendsAttribute>(p)))
                info.Properties.RemoveAt(i);
        }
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
