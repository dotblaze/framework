using DotBlaze;
using DotBlaze.Backup;
using DotBlaze.Excel;
using DotBlaze.Scout;
using DotBlaze.Pennant;
using DotBlaze.OpenApi;
using FluentValidation;
using Amazon.S3;
using DotBlaze.SEO;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class BackendTest(BlogApp app) : IClassFixture<BlogApp>
{
    public sealed class Input : FormRequest<Input>
    {
        public string Email { get; set; } = "";
        public int Count { get; set; }
        public decimal Price { get; set; }
        public override void Rules(RuleSet<Input> r)
        {
            r.Field(x => x.Email).EmailAddress();
            r.Field(x => x.Count).InclusiveBetween(1, 50);
            r.Field(x => x.Price).GreaterThan(0m);
        }
    }

    [Fact]
    public void Article_tag_emits_encoded_metadata_without_wrapper()
    {
        var helper = new SeoTagHelper
        {
            Metadata = new Metadata("Site", "Description"),
            Canonical = new Uri("https://example.test/post"),
            Kind = PageKind.Article,
            PageTitle = "<Post>"
        };
        var output = new TagHelperOutput("dbz-seo", new(), (_, _) => throw new InvalidOperationException());
        helper.Process(new TagHelperContext(new(), new Dictionary<object, object>(), "seo"), output);
        Assert.Null(output.TagName);
        var html = output.Content.GetContent();
        Assert.Contains("<title>&lt;Post&gt;</title>", html);
        Assert.Contains("\"@type\":\"Article\"", html);
    }

    [Fact]
    public async Task Schemas_flags_and_streams()
    {
        var json = RequestSchema.Infer(typeof(Input), Assert.Fail);
        Assert.Contains("minimum", json);
        Assert.Contains("maximum", json);
        Assert.Contains("exclusiveMinimum", json);
        Assert.Contains("format", json);
        var flag = new FakeFlag();
        flag.Set("a", true);
        Assert.True(await flag.Active("a"));
        Assert.False(await flag.Active("b"));
        foreach (var format in new[] { ExportFormat.Csv, ExportFormat.Xlsx })
        {
            using var stream = new MemoryStream();
            TabularFile.WriteTo(stream, ["value"], Enumerable.Range(1, 10001).Select(i => new[] { i.ToString() }), format);
            stream.Position = 0;
            var rows = format == ExportFormat.Csv ? TabularFile.ReadCsv(stream, 11000) : TabularFile.ReadXlsx(stream, 11000);
            Assert.Equal("10001", rows.Rows.Last()[0]);
            Assert.Throws<OperationCanceledException>(() => TabularFile.WriteTo(stream, ["value"], [], format, new(true)));
        }
    }

    [Fact]
    public void Panel_and_standalone_import_retry_only_failed_rows()
    {
        var export = TabularFile.Write("rows", ["name"], [["=1+1"], ["retry"]], ExportFormat.Csv);
        var data = TabularFile.ReadCsv(new MemoryStream(export.Content));
        var panel = DotBlaze.Actions.TabularFile.ReadCsv(new MemoryStream(export.Content));
        Assert.Equal(data.Headers, panel.Headers);
        Assert.Equal(data.Rows, panel.Rows);
        var saved = new List<string>();
        var failed = Assert.Single(TabularFile.Import(data, row =>
        {
            if (row["name"] == "retry") return "Unavailable";
            saved.Add(row["name"]);
            return null;
        }));
        Assert.Equal(3, failed.Row);
        Assert.Empty(TabularFile.Import(new(data.Headers, [failed.Values]), row => { saved.Add(row["name"]); return null; }));
        Assert.Equal(["'=1+1", "retry"], saved);
        var workbook = TabularFile.Write("rows", ["name"], [[new string('a', 10000)]], ExportFormat.Xlsx);
        Assert.Throws<FormatException>(() => TabularFile.ReadXlsx(new MemoryStream(workbook.Content), maximumBytes: workbook.Content.Length));
    }

    [Fact]
    public Task Reindex_large_tenant_in_batches() => app.Run(async () =>
    {
        static async IAsyncEnumerable<Entry> Rows()
        {
            await Task.Yield();
            for (int i = 1; i <= 20000; i++) yield return new(i, i % 2, "item");
        }
        var index = new MemoryIndex();
        var search = new Search<long>(index, 1, (_, ids) => Task.FromResult<IReadOnlyList<long>>(ids));
        await search.Import(Rows(), 127);
        await search.Import(Rows(), 500);
        Assert.Equal(10000, (await search.Find("item")).Count);
        Assert.Empty(await index.Match(0, "item"));
    });

    [Fact]
    public async Task Native_dump_round_trip()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var disk = root.CreateSubdirectory("disk").FullName;
            var archive = root.CreateSubdirectory("archive").FullName;
            var dump = Environment.GetEnvironmentVariable("DBZ_F16_DUMP");
            using Stream stream = dump == null ? new MemoryStream("database"u8.ToArray()) : File.OpenRead(dump);
            var snapshot = Snapshot.FromDump(stream, disk, archive);
            var target = Path.Combine(root.FullName, "restored");
            if (Environment.GetEnvironmentVariable("DBZ_S3_TEST") == "1")
            {
                const string endpoint = "http://127.0.0.1:54178";
                using var client = new AmazonS3Client("S3RVER", "S3RVER", new AmazonS3Config
                {
                    ServiceURL = endpoint, ForcePathStyle = true, AuthenticationRegion = "us-east-1",
                    RequestChecksumCalculation = Amazon.Runtime.RequestChecksumCalculation.WHEN_REQUIRED
                });
                var storage = new DotBlaze.Drivers.S3Filesystem(client, "dbzf16", null, null, endpoint, true, "us-east-1") { Chunked = false };
                var receipt = await Replica.Upload(snapshot, storage);
                await Replica.Restore(receipt, storage, target);
            }
            else Snapshot.Restore(snapshot, target);
            Snapshot.Verify(target);
            var restored = Path.Combine(target, "database.dump");
            stream.Position = 0;
            Assert.Equal(await System.Security.Cryptography.SHA256.HashDataAsync(stream),
                System.Security.Cryptography.SHA256.HashData(await File.ReadAllBytesAsync(restored)));
            if (dump != null) File.Copy(restored, dump + ".restored");
        }
        finally { root.Delete(true); }
    }
}
