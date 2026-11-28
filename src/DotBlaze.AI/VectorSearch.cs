using System.ComponentModel;
using System.Linq.Expressions;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotBlaze.Support;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>How a search string is embedded: provider, model, dimensions, and an optional cache.</summary>
public sealed record EmbeddingOptions(string? Provider = null, string? Model = null, int? Dimensions = null, TimeSpan? Cache = null, string? CacheStore = null)
{
    internal async Task<float[]> Embed(string text, CancellationToken cancellationToken = default)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        var pending = Embeddings.For([text]);
        if (Dimensions is { } dimensions) pending.Dimensions(dimensions);
        if (Cache is { } cache) pending.Cache(cache, CacheStore);
        return (await pending.Generate(Provider, Model, cancellationToken)).Embeddings[0];
    }
}

/// <summary>
/// Embeddings for strings and vector queries by text: <c>await "Napa Valley".ToEmbeddings()</c>,
/// <c>DB.Table("documents").WhereVectorSimilarTo("embedding", "best wineries")</c>.
/// </summary>
public static class VectorSearchExtensions
{
    /// <summary>The embedding vector of <paramref name="text"/> (like Laravel's <c>Str::of($text)->toEmbeddings()</c>).</summary>
    public static Task<float[]> ToEmbeddings(this string text, int? dimensions = null, TimeSpan? cache = null,
        string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        new EmbeddingOptions(provider, model, dimensions, cache).Embed(text, cancellationToken);

    public static Task<float[]> ToEmbeddings(this Stringable text, int? dimensions = null, TimeSpan? cache = null,
        string? provider = null, string? model = null, CancellationToken cancellationToken = default) =>
        text.Value.ToEmbeddings(dimensions, cache, provider, model, cancellationToken);

    // ---- DB.Table(...): the text is embedded once, when the query runs ----

    public static TableQuery WhereVectorSimilarTo(this TableQuery query, string column, string text, double minSimilarity = 0.6, bool order = true, EmbeddingOptions? embedding = null) =>
        query.WhereVectorSimilarTo(column, Loader(text, embedding), minSimilarity, order);

    public static TableQuery OrWhereVectorSimilarTo(this TableQuery query, string column, string text, double minSimilarity = 0.6, bool order = true, EmbeddingOptions? embedding = null) =>
        query.OrWhereVectorSimilarTo(column, Loader(text, embedding), minSimilarity, order);

    public static TableQuery WhereVectorDistanceLessThan(this TableQuery query, string column, string text, double maxDistance, EmbeddingOptions? embedding = null) =>
        query.WhereVectorDistanceLessThan(column, Loader(text, embedding), maxDistance);

    public static TableQuery SelectVectorDistance(this TableQuery query, string column, string text, string @as = "distance", EmbeddingOptions? embedding = null) =>
        query.SelectVectorDistance(column, Loader(text, embedding), @as);

    public static TableQuery OrderByVectorDistance(this TableQuery query, string column, string text, EmbeddingOptions? embedding = null) =>
        query.OrderByVectorDistance(column, Loader(text, embedding));

    // ---- model queries: EF needs the vector up front, so these are awaited ----

    /// <summary><c>(await Document.Query().WhereVectorSimilarTo(d =&gt; d.Embedding, "best wineries")).Take(10).Get()</c>.</summary>
    public static async Task<Query<T>> WhereVectorSimilarTo<T>(this Query<T> query, Expression<Func<T, float[]?>> column, string text,
        double minSimilarity = 0.6, bool order = true, EmbeddingOptions? embedding = null, CancellationToken cancellationToken = default) where T : Model<T>, new() =>
        query.WhereVectorSimilarTo(column, await (embedding ?? new()).Embed(text, cancellationToken), minSimilarity, order);

    public static async Task<Query<T>> OrderByVectorDistance<T>(this Query<T> query, Expression<Func<T, float[]?>> column, string text,
        EmbeddingOptions? embedding = null, CancellationToken cancellationToken = default) where T : Model<T>, new() =>
        query.OrderByVectorDistance(column, await (embedding ?? new()).Embed(text, cancellationToken));

    static Func<Task<float[]>> Loader(string text, EmbeddingOptions? embedding)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(text);
        return () => (embedding ?? new()).Embed(text);
    }
}

/// <summary>
/// Agent tool that searches the application's own data by meaning, like Laravel's <c>SimilaritySearch</c> tool. The model
/// calls it with a <c>query</c> string; the query is embedded and matched against a pgvector column, or passed to your closure.
/// </summary>
public sealed class SimilaritySearch : DelegatingAIFunction
{
    public const string DefaultName = "similarity_search";
    public const string DefaultDescription = "Search the application's records for content similar in meaning to the query. Returns the closest matches.";

    readonly Func<string, CancellationToken, Task<IEnumerable<object>>> search;
    readonly string name, description;

    SimilaritySearch(Func<string, CancellationToken, Task<IEnumerable<object>>> search, string name, string description)
        : base(AIFunctionFactory.Create(Handler(search), name, description))
    {
        this.search = search;
        this.name = name;
        this.description = description;
    }

    public override string Name => name;
    public override string Description => description;

    /// <summary>Search with your own code; return rows, models, or any serializable objects.</summary>
    public static SimilaritySearch Using(Func<string, CancellationToken, Task<IEnumerable<object>>> search) => new(search, DefaultName, DefaultDescription);
    public static SimilaritySearch Using(Func<string, Task<IEnumerable<object>>> search) => Using((query, _) => search(query));

    /// <summary>
    /// Search a model's <c>float[]</c> vector column (PostgreSQL with pgvector), most similar first. <paramref name="constrain"/>
    /// adds conditions, such as <c>q =&gt; q.Where(d =&gt; d.TeamId == teamId)</c>. The vector property is left out of the results.
    /// </summary>
    public static SimilaritySearch UsingModel<TModel>(Expression<Func<TModel, float[]?>> column, double minSimilarity = 0.6, int limit = 10,
        Func<Query<TModel>, Query<TModel>>? constrain = null, EmbeddingOptions? embedding = null) where TModel : Model<TModel>, new()
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        var property = (column.Body as MemberExpression)?.Member.Name;
        return Using(async (text, cancellationToken) =>
        {
            var vector = await (embedding ?? new()).Embed(text, cancellationToken);
            var models = await (constrain ?? (q => q))(Model<TModel>.Query()).WhereVectorSimilarTo(column, vector, minSimilarity).Take(limit).Get();
            return models.Select(m => Without(JsonSerializer.SerializeToNode(m, ModelJson.Options)!, property));
        });
    }

    /// <summary>
    /// Search a table's vector column with <c>DB.Table</c> (PostgreSQL with pgvector). Each row includes its cosine
    /// <c>distance</c>; the vector column itself is left out.
    /// </summary>
    public static SimilaritySearch UsingTable(string table, string column, double minSimilarity = 0.6, int limit = 10,
        Func<TableQuery, TableQuery>? constrain = null, EmbeddingOptions? embedding = null, string? connection = null)
    {
        ArgumentOutOfRangeException.ThrowIfLessThan(limit, 1);
        return Using(async (text, cancellationToken) =>
        {
            var vector = await (embedding ?? new()).Embed(text, cancellationToken);
            var query = (constrain ?? (q => q))(DB.Connection(connection).Table(table));
            var rows = await query.SelectVectorDistance(column, vector).WhereVectorSimilarTo(column, vector, minSimilarity).Limit(limit).Get();
            foreach (var row in rows) row.Remove(column);
            return rows;
        });
    }

    public SimilaritySearch WithDescription(string value) => new(search, name, value);
    public SimilaritySearch WithName(string value) => new(search, value, description);

    static Func<string, CancellationToken, Task<object>> Handler(Func<string, CancellationToken, Task<IEnumerable<object>>> search) =>
        async ([Description("What to search for, in natural language.")] string query, CancellationToken cancellationToken) =>
        {
            var results = (await search(query, cancellationToken)).ToList();
            if (results.Count == 0) return "No matching results.";
            return JsonSerializer.SerializeToElement(results, ModelJson.Options);
        };

    static JsonNode Without(JsonNode node, string? property)
    {
        if (node is JsonObject json && property is not null)
            foreach (var key in json.Select(p => p.Key).Where(k => string.Equals(k, property, StringComparison.OrdinalIgnoreCase)).ToList())
                json.Remove(key);
        return node;
    }
}
