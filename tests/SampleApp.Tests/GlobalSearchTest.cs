using System.Diagnostics;
using System.Linq.Expressions;
using System.Net.Http.Json;
using DotBlaze;
using DotBlaze.Panel;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.TestHost;
using Microsoft.Extensions.DependencyInjection;
using SampleApp.Models;
using Xunit.Abstractions;

namespace SampleApp.Tests;

public sealed class SearchPanelApp : BlogApp
{
    protected override void ConfigureWebHost(IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.ConfigureTestServices(services => services.AddPanel(DotBlaze.Panel.Panel.Make()
            .Id("find").Path("find").Access(_ => Task.FromResult(Auth.Check())).GlobalSearch()
            .Resources(typeof(SectionA), typeof(SectionB), typeof(SectionC), typeof(SectionD), typeof(SectionE))));
    }

    public abstract class Section : DotBlaze.Panel.Resources.Resource<Post>
    {
        public override string Slug => GetType().Name.ToLowerInvariant();
        public override Query<Post> GetQuery()
        {
            var prefix = Slug;
            return Post.Where(p => p.Title.StartsWith(prefix));
        }
        protected override Expression<Func<Post, bool>> GlobalSearch(string term) => p => p.Title.Contains(term);
        protected override string GlobalSearchTitle(Post record) => record.Title;
    }

    public sealed class SectionA : Section;
    public sealed class SectionB : Section;
    public sealed class SectionC : Section;
    public sealed class SectionD : Section;
    public sealed class SectionE : Section;
}

[Collection("app")]
public sealed class GlobalSearchTest(SearchPanelApp app, ITestOutputHelper output) : IClassFixture<SearchPanelApp>
{
    [Fact]
    public async Task Five_resources_limit_candidates_and_results_without_per_record_queries()
    {
        var browser = await app.SignUp("search@example.test");
        await app.Run(async () =>
        {
            var owner = await User.Where(u => u.Email == "search@example.test").FirstOrFail();
            await DB.Transaction(async () =>
            {
                foreach (var section in "abcde")
                foreach (var batch in Enumerable.Range(0, 1000).Chunk(100))
                    await DB.Table("posts").Insert(batch.Select(i => new
                    {
                        user_id = owner.Id, title = $"section{section} item {i}", body = "Fixture"
                    }).ToArray());
            });
        });

        int queries = 0;
        using var listener = await app.Run(() => Task.FromResult(Instrumentation.Listen<QueryExecuted>(q =>
        {
            if (q.Sql.Contains("posts", StringComparison.OrdinalIgnoreCase)) Interlocked.Increment(ref queries);
        })));
        var latency = new List<double>();
        for (var i = 0; i < 21; i++)
        {
            queries = 0;
            var timer = Stopwatch.StartNew();
            var hits = await browser.GetFromJsonAsync<List<SearchHit>>("/find/_search?term=item%20999");
            if (i != 0) latency.Add(timer.Elapsed.TotalMilliseconds);
            Assert.Equal(5, hits!.Count);
            Assert.Equal(5, queries);
        }
        latency.Sort();
        output.WriteLine($"SQLite or configured CI database, 5 x 1000 records, 5 record queries. p50 {latency[9]:F2} ms, p95 {latency[18]:F2} ms.");
        queries = 0;
        var many = await browser.GetFromJsonAsync<List<SearchHit>>("/find/_search?term=item");
        Assert.Equal(20, many!.Count);
        Assert.Equal(4, queries);
        Assert.All(many.GroupBy(h => h.Url.Split('/')[2]), group => Assert.Equal(5, group.Count()));
    }
}
