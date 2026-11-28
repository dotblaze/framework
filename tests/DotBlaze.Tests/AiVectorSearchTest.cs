using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using DotBlaze.Support;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class AiVectorSearchTest
{
    // A second, never-opened PostgreSQL connection: SQL is compiled with its grammar, no server needed.
    static Task<TestApp> App() => TestApp.Create(new()
    {
        ["database:connections:pgsql:driver"] = "pgsql",
        ["database:connections:pgsql:host"] = "127.0.0.1",
        ["database:connections:pgsql:database"] = "dotblaze",
        ["database:connections:pgsql:username"] = "postgres",
    }, configure: services => new AiServiceProvider().Register(services, new ConfigurationBuilder().Build()));

    static readonly float[] Vector = [0.1f, 0.2f, 0.3f];
    const string Literal = "[0.1,0.2,0.3]";

    static TableQuery Postgres(string table) => DB.Connection("pgsql").Table(table);

    [Fact]
    public void Vector_math_measures_and_ranks_by_cosine_similarity()
    {
        Assert.Equal(1, VectorMath.CosineSimilarity([1f, 0f], [2f, 0f]), 6);
        Assert.Equal(0, VectorMath.CosineSimilarity([1f, 0f], [0f, 3f]), 6);
        Assert.Equal(-1, VectorMath.CosineSimilarity([1f, 1f], [-1f, -1f]), 6);
        Assert.Equal(0, VectorMath.CosineSimilarity([0f, 0f], [1f, 0f]));
        Assert.Equal(2, VectorMath.CosineDistance([1f, 0f], [-1f, 0f]), 6);
        Assert.Throws<ArgumentException>(() => VectorMath.CosineSimilarity([1f], [1f, 2f]));

        Assert.Equal(Literal, VectorMath.ToLiteral(Vector));
        Assert.Equal(Vector, VectorMath.Parse(Literal));
        Assert.Throws<ArgumentException>(() => VectorMath.ToLiteral([]));
        Assert.Throws<ArgumentException>(() => VectorMath.ToLiteral([float.NaN]));

        var docs = new[] { ("wine", new[] { 1f, 0f }), ("cheese", new[] { 0.7f, 0.7f }), ("cars", new[] { 0f, 1f }), ("empty", null!) };
        var ranked = docs.RankBySimilarity(d => d.Item2, [1f, 0.1f], minSimilarity: 0.5);
        Assert.Equal(["wine", "cheese"], ranked.Select(m => m.Item.Item1));
        Assert.True(ranked[0].Similarity > ranked[1].Similarity);
        Assert.Equal(["wine"], docs.RankBySimilarity(d => d.Item2, [1f, 0.1f], limit: 1).Select(m => m.Item.Item1));
    }

    [Fact]
    public async Task Table_vector_clauses_compile_to_parameterized_pgvector_sql()
    {
        var app = await App();
        await app.Run(() =>
        {
            var (sql, bindings) = Postgres("documents").Select("id", "title").SelectVectorDistance("embedding", Vector)
                .Where("team_id", 5).WhereVectorSimilarTo("embedding", Vector, minSimilarity: 0.4).Limit(10).ToSql();
            Assert.Equal("SELECT id, title, (embedding <=> {0}::vector) AS distance FROM documents " +
                         "WHERE team_id = {1} AND 1 - (embedding <=> {2}::vector) >= {3} " +
                         "ORDER BY (embedding <=> {4}::vector) ASC LIMIT 10", sql);
            Assert.Equal(new object?[] { Literal, 5, Literal, 0.4, Literal }, bindings);

            (sql, bindings) = Postgres("documents").SelectVectorDistance("embedding", Vector, "score")
                .WhereVectorDistanceLessThan("embedding", Vector, 0.3).OrWhereVectorSimilarTo("embedding", Vector, order: false)
                .OrderByVectorDistance("embedding", Vector).OrderBy("id").ToSql();
            Assert.Equal("SELECT documents.*, (embedding <=> {0}::vector) AS score FROM documents " +
                         "WHERE (embedding <=> {1}::vector) <= {2} OR 1 - (embedding <=> {3}::vector) >= {4} " +
                         "ORDER BY (embedding <=> {5}::vector) ASC, id ASC", sql);
            Assert.Equal(new object?[] { Literal, Literal, 0.3, Literal, 0.6, Literal }, bindings);
            Assert.DoesNotContain("0.1", sql);   // values are bindings, never part of the SQL

            // Select/OrderBy replace earlier vector columns and orders together with their bindings.
            (sql, bindings) = Postgres("documents").SelectVectorDistance("embedding", Vector).Select("id").Where("id", 1).ToSql();
            Assert.Equal("SELECT id FROM documents WHERE id = {0}", sql);
            Assert.Equal(new object?[] { 1 }, bindings);
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Vector_queries_are_rejected_without_pgvector()
    {
        var app = await App();
        await app.Run(() =>
        {
            if (TestApp.Driver == "pgsql") return Task.CompletedTask;
            var table = Assert.Throws<NotSupportedException>(() => DB.Table("documents").WhereVectorSimilarTo("embedding", Vector));
            Assert.Contains("pgvector", table.Message);
            Assert.Throws<NotSupportedException>(() => DB.Table("documents").OrderByVectorDistance("embedding", Vector));
            Assert.Throws<NotSupportedException>(() => DB.Table("documents").SelectVectorDistance("embedding", () => Task.FromResult(Vector)));
            Assert.Throws<NotSupportedException>(() => Book.Query().WhereVectorSimilarTo(b => null, Vector));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Vector_columns_are_pgvector_on_postgres_and_json_text_elsewhere()
    {
        var app = await App();
        await app.Run(() =>
        {
            static string Sql(DotBlazeDbContext db) => string.Join("\n", db.GetService<IMigrationsSqlGenerator>()
                .Generate(Schema.Record(db.Driver, new DatabaseConnection(db).Quote, () =>
                {
                    Schema.EnsureVectorExtensionExists();
                    Schema.Create("documents", t =>
                    {
                        t.Id();
                        t.Text("body");
                        t.Vector("embedding", dimensions: 1536).Nullable().Index();
                    });
                })).Select(c => c.CommandText));

            var postgres = Sql(DB.Connection("pgsql").Context);
            Assert.Contains("CREATE EXTENSION IF NOT EXISTS vector", postgres);
            Assert.Contains("embedding vector(1536)", postgres);
            Assert.Contains("USING hnsw (embedding vector_cosine_ops)", postgres);

            var sqlite = Sql(DB.Connection("sqlite").Context);
            Assert.DoesNotContain("EXTENSION", sqlite);
            Assert.Contains("\"embedding\" TEXT NULL", sqlite);
            Assert.DoesNotContain("documents_embedding_index", sqlite);
            Assert.Throws<ArgumentOutOfRangeException>(() => new Blueprint("x").Vector("embedding", 0));
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Without_pgvector_vectors_are_stored_as_json_and_ranked_in_memory()
    {
        if (TestApp.Driver != "sqlite") return;
        var app = await App();
        await app.Run(async () =>
        {
            await DB.Statement("CREATE TABLE notes (id INTEGER PRIMARY KEY, body TEXT, embedding TEXT)");
            await DB.Table("notes").Insert(new object[]
            {
                new { id = 1, body = "Napa wine", embedding = new[] { 1f, 0f } },
                new { id = 2, body = "Car repair", embedding = new[] { 0f, 1f } },
            });
            Assert.Equal("[1,0]", await DB.Table("notes").Where("id", 1).Value("embedding"));

            var rows = await DB.Table("notes").Get();
            var best = rows.RankBySimilarity(r => VectorMath.Parse((string)r["embedding"]!), [0.9f, 0.1f], minSimilarity: 0.5);
            Assert.Equal("Napa wine", Assert.Single(best).Item["body"]);
        });
    }

    [Fact]
    public async Task Strings_are_embedded_once_when_the_query_runs()
    {
        var app = await App();
        await app.Run(async () =>
        {
            Embeddings.Fake((IReadOnlyList<float[]>)[[0.5f, 0.25f]], (IReadOnlyList<float[]>)[[1f, 2f]], (IReadOnlyList<float[]>)[[3f, 4f]]);
            Assert.Equal(new[] { 0.5f, 0.25f }, await "Napa Valley has great wine.".ToEmbeddings(dimensions: 2));
            Embeddings.AssertGenerated(r => r.Inputs.SequenceEqual(["Napa Valley has great wine."]) && r.Dimensions == 2);
            Assert.Equal(new[] { 1f, 2f }, await Str.Of("  wine ").Trim().ToEmbeddings());

            var (sql, bindings) = Postgres("documents").WhereVectorSimilarTo("embedding", "best wineries", minSimilarity: 0.4).ToSql();
            Assert.Equal("SELECT * FROM documents WHERE 1 - (embedding <=> {0}::vector) >= {1} ORDER BY (embedding <=> {2}::vector) ASC", sql);
            Embeddings.AssertNotGenerated(r => r.Inputs[0] == "best wineries");   // nothing is embedded until the query runs
            Assert.Same(bindings[0], bindings[2]);
            Assert.Equal(new object?[] { "[3,4]", 0.4, "[3,4]" }, await DeferredVector.Resolve(bindings));   // one embedding for both clauses
            Embeddings.AssertGenerated(r => r.Inputs[0] == "best wineries");
            Assert.Throws<ArgumentException>(() => Postgres("documents").WhereVectorSimilarTo("embedding", " "));
        });
    }

    [Fact]
    public async Task Similarity_search_tool_embeds_the_query_and_returns_matches_to_the_model()
    {
        var app = await App();
        await app.Run(async () =>
        {
            var docs = new[] { new { Title = "Napa wineries", Embedding = new[] { 1f, 0f } }, new { Title = "Car repair", Embedding = new[] { 0f, 1f } } };
            var tool = SimilaritySearch.Using(async (query, cancellationToken) =>
            {
                var vector = await query.ToEmbeddings(cancellationToken: cancellationToken);
                return docs.RankBySimilarity(d => d.Embedding, vector, minSimilarity: 0.5).Select(m => new { m.Item.Title, m.Similarity });
            }).WithDescription("Search the travel guides.");
            Assert.Equal("similarity_search", tool.Name);
            Assert.Equal("Search the travel guides.", tool.Description);
            Assert.Contains("\"query\"", tool.JsonSchema.GetRawText());

            var fake = Ai.Fake();   // installed first: Ai.Fake() replaces feature fakes
            Embeddings.Fake((IReadOnlyList<float[]>)[[0.9f, 0.1f]], (IReadOnlyList<float[]>)[[-1f, -1f]]);
            fake.Respond(new ChatResponse(new ChatMessage(ChatRole.Assistant,
                [new FunctionCallContent("call-1", "similarity_search", new Dictionary<string, object?> { ["query"] = "where to drink wine" })])));
            fake.Respond(input =>
            {
                var result = JsonSerializer.Serialize(Assert.Single(input.Messages.SelectMany(m => m.Contents).OfType<FunctionResultContent>()).Result);
                Assert.Contains("Napa wineries", result);
                Assert.DoesNotContain("Car repair", result);
                return new(new ChatMessage(ChatRole.Assistant, "Visit Napa."));
            });
            var response = await Ai.Agent("Use the search tool.").UsingTools(tool).Prompt("Wine trip ideas?");
            Assert.Equal("Visit Napa.", response.Text);
            Embeddings.AssertGenerated(r => r.Inputs[0] == "where to drink wine");

            Assert.Equal("No matching results.", (await tool.InvokeAsync(new AIFunctionArguments { ["query"] = "nothing" }))?.ToString());
        });
    }
}
