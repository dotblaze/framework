using System.Text;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Tests;

[Collection("database")]
public class HttpClientTest
{
    sealed record UserDto(int Id, string Name);

    [Fact]
    public async Task Fake_matches_patterns_and_records_requests()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Http.Fake(new()
            {
                ["api.example.com/users*"] = Http.Response(new[] { new { id = 1, name = "Ali" } }, 200, new { X_Total = "1" }),
                ["api.example.com/broken"] = Http.Response("oops", 500),
                ["api.example.com/csv"] = Http.Response("a,b", 200, new Dictionary<string, object?> { ["Content-Type"] = "text/csv" }),
            });

            var res = await Http.WithToken("t0k3n").Get("https://api.example.com/users", new { page = 2 });
            Assert.True(res.Successful());
            Assert.Equal("Ali", Assert.Single(res.Json<List<UserDto>>()!).Name);
            Assert.Equal("1", res.Header("X_Total"));

            await Http.AsForm().Post("https://api.example.com/form", new { name = "Ali" });
            Assert.StartsWith("text/csv", (await Http.Get("https://api.example.com/csv")).Header("Content-Type"));

            var failed = await Http.Retry(3).Get("https://api.example.com/broken");
            Assert.True(failed.ServerError());
            Assert.Throws<HttpRequestException>(() => failed.Throw());

            Http.AssertSent(r => r.Url == "https://api.example.com/users?page=2" && r.Headers["Authorization"] == "Bearer t0k3n");
            Http.AssertSent(r => r.Method == "POST" && r.Body == "name=Ali" && r.Headers["Content-Type"].StartsWith("application/x-www-form-urlencoded"));
            Http.AssertNotSent(r => r.Url.Contains("other.example.com"));
            Http.AssertSentCount(1 + 1 + 1 + 3);   // retried 3 times on 500
        });
    }

    [Fact]
    public async Task Json_body_by_default_and_unmatched_urls_get_empty_200()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var fake = Http.Fake();
            var res = await Http.Post("https://anything.test/items", new { title = "x" });

            Assert.True(res.Ok());
            Assert.Equal("", res.Body);
            fake.AssertSent(r => r.Body == """{"title":"x"}""");
        });
    }
}

[Collection("database")]
public class HttpClientRequestTest
{
    [Fact]
    public async Task Attachments_are_sent_as_multipart_and_survive_a_retry()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Http.Fake(new() { ["*"] = Http.Sequence().PushStatus(503).Push(new { ok = true }) });
            var response = await Http.Attach("photo", [1, 2, 3], "me.png", "image/png").Attach("note", "hello").Retry(2).Post("https://a.test/upload", new { album = 7 });
            Assert.True(response.Ok());
            Http.AssertSentCount(2);
            Http.AssertSent(r => r.Headers["Content-Type"].StartsWith("multipart/form-data") && r.Body.Contains("name=album") && r.Body.Contains("7")
                && r.Body.Contains("filename=me.png") && r.Body.Contains("Content-Type: image/png") && r.Body.Contains("hello"));
            var bodies = ((HttpFake)Facade.Resolve<IHttpClientFactory>()).Sent.Select(r => r.Body.Length).ToList();
            Assert.Equal(bodies[0], bodies[1]);
            await Assert.ThrowsAsync<InvalidOperationException>(() => Http.Attach("a", "b").Post("https://a.test", "text"));
        });
    }

    [Fact]
    public async Task Basic_auth_and_query_parameters()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Http.Fake();
            await Http.WithBasicAuth("ali", "p:ä").WithQueryParameters(new { api_version = 2, q = "a&b" }).Post("https://a.test/x?y=1", new { z = 1 });
            var expected = "Basic " + Convert.ToBase64String(Encoding.UTF8.GetBytes("ali:p:ä"));
            Http.AssertSent(r => r.Url == "https://a.test/x?y=1&api_version=2&q=a%26b" && r.Headers["Authorization"] == expected && r.Body == """{"z":1}""");
        });
    }

    [Fact]
    public async Task Sequences_and_stray_requests()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            Http.Fake(new()
            {
                ["a.test/"] = Http.Sequence().Push("1").PushStatus(404),
                ["b.test/"] = Http.Sequence().Push("1").WhenEmpty(Http.Response("last")),
                ["a.test/x*"] = Http.Response("known"),
            });
            Assert.Equal("1", (await Http.Get("https://a.test")).Body);
            Assert.Equal(404, (await Http.Get("https://a.test")).Status);
            Assert.Contains("more requests", (await Assert.ThrowsAsync<InvalidOperationException>(() => Http.Retry(3).Get("https://a.test"))).Message);
            Assert.Equal(["1", "last", "last"], new[] { (await Http.Get("https://b.test")).Body, (await Http.Get("https://b.test")).Body, (await Http.Get("https://b.test")).Body });

            Assert.True((await Http.Get("https://stray.test")).Ok());
            Http.PreventStrayRequests();
            Assert.Equal("known", (await Http.Get("https://a.test/x")).Body);
            Assert.Contains("https://stray.test", (await Assert.ThrowsAsync<InvalidOperationException>(() => Http.Get("https://stray.test"))).Message);
        });
    }
}

[Collection("database")]
public class StorageTest
{
    [Fact]
    public async Task Local_disk_put_get_list_delete_and_url()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await Storage.Put("notes/a.txt", "hello");
            await Storage.Disk("public").Put("avatars/1.jpg", [1, 2, 3]);

            Assert.Equal("hello", await Storage.Get("notes/a.txt"));
            Assert.True(await Storage.Exists("notes/a.txt"));
            Assert.Equal(3, await Storage.Disk("public").Size("avatars/1.jpg"));
            Assert.Equal(["notes/a.txt"], await Storage.Files("notes"));
            Assert.Equal("/storage/avatars/1.jpg", Storage.Disk("public").Url("avatars/1.jpg"));
            Assert.Throws<InvalidOperationException>(() => Storage.Url("notes/a.txt"));   // private disk

            await Storage.Delete("notes/a.txt");
            Assert.False(await Storage.Exists("notes/a.txt"));
        });
    }

    // The same checks run against the local disk and an S3-compatible server.
    internal static async Task Files_can_be_moved_listed_and_described(IFilesystem disk, bool visibilities = true)
    {
        await disk.Put("a/one.txt", "1");
        await disk.Copy("a/one.txt", "a/b/two.txt");
        await disk.Copy("a/one.txt", "a/b/c/three.txt");
        await disk.Copy("a/one.txt", "/a/one.txt");   // onto itself: nothing is lost
        await disk.Move("a/one.txt", "a/one.txt");
        Assert.Equal("1", await disk.Get("a/one.txt"));

        Assert.Equal(["a/one.txt"], await disk.Files("a"));
        Assert.Equal(["a/b/c/three.txt", "a/b/two.txt", "a/one.txt"], (await disk.AllFiles("a")).Order(StringComparer.Ordinal));
        Assert.Equal(["a/b"], await disk.Directories("a"));
        Assert.Equal(["a/b", "a/b/c"], await disk.AllDirectories("a"));
        Assert.Empty(await disk.AllFiles("missing"));

        await disk.Put("target.txt", "old");
        await disk.Move("a/one.txt", "target.txt");
        Assert.False(await disk.Exists("a/one.txt"));
        Assert.Equal("1", await disk.Get("target.txt"));
        await Assert.ThrowsAnyAsync<Exception>(() => disk.Move("missing.txt", "target.txt"));
        Assert.Equal("1", await disk.Get("target.txt"));

        await disk.Append("log.txt", "b");
        await disk.Append("log.txt", "c");
        await disk.Prepend("log.txt", "a", separator: "|");
        Assert.Equal("a|b\nc", await disk.Get("log.txt"));

        Assert.InRange(await disk.LastModified("log.txt"), DateTimeOffset.UtcNow.AddMinutes(-2), DateTimeOffset.UtcNow.AddMinutes(2));
        Assert.Equal("text/plain", await disk.MimeType("log.txt"));
        if (!visibilities) await Assert.ThrowsAsync<NotSupportedException>(() => disk.GetVisibility("log.txt"));
        else foreach (var visibility in new[] { Visibility.Public, Visibility.Private })
        {
            await disk.SetVisibility("log.txt", visibility);
            Assert.Equal(visibility, await disk.GetVisibility("log.txt"));
        }

        var download = await disk.Download("log.txt", "report.txt");
        Assert.Equal(("report.txt", "text/plain"), (download.FileDownloadName, download.ContentType));
        await using (download.FileStream) Assert.Equal('a', download.FileStream.ReadByte());
        Assert.Equal(404, (await Assert.ThrowsAsync<HttpException>(() => disk.Download("missing.txt"))).StatusCode);

        await disk.Put("ab/keep.txt", "x");   // starts with "a" too
        await disk.DeleteDirectory("a");
        await disk.DeleteDirectory("missing");
        Assert.Empty(await disk.AllFiles("a"));
        foreach (var root in new[] { "", "/" }) await Assert.ThrowsAsync<ArgumentException>(() => disk.DeleteDirectory(root));
        Assert.Equal(["ab/keep.txt", "log.txt", "target.txt"], (await disk.AllFiles()).Order(StringComparer.Ordinal));
        await disk.DeleteDirectory("ab");
        await disk.Delete("log.txt");
        await disk.Delete("target.txt");
    }

    [Fact]
    public async Task Local_disk_moves_lists_and_describes_files()
    {
        if (OperatingSystem.IsWindows()) return;
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await Files_can_be_moved_listed_and_described(Storage.Disk());
            await Assert.ThrowsAsync<ArgumentException>(() => Storage.DeleteDirectory("a/.."));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Storage.DeleteDirectory("../other"));
            await Storage.MakeDirectory("empty");
            Assert.Equal(["empty"], await Storage.Directories());
        });
    }

    [Fact]
    public async Task Paths_cannot_escape_the_disk()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Storage.Put("../outside.txt", "x"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => Storage.Get("notes/../../secret"));
        });
    }

    [Fact]
    public async Task Fake_disk_and_uploaded_file_store()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var disk = Storage.Fake("public");
            var bytes = Encoding.UTF8.GetBytes("image");
            IFormFile upload = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "avatar", "Me.PNG");

            var path = await upload.Store("avatars", disk: "public");
            Assert.Matches(@"^avatars/[A-Za-z0-9]{40}\.png$", path);
            disk.AssertExists(path);
            disk.AssertMissing("avatars/other.png");

            var evil = new FormFile(new MemoryStream(bytes), 0, bytes.Length, "avatar", "x.php%00.png/../../a");
            Assert.DoesNotContain("..", await evil.Store("avatars", disk: "public"));
        });
    }

    [Theory]
    [InlineData(null, "https://assets.s3.ap-southeast-1.amazonaws.com")]
    [InlineData("https://cdn.example.test/media/", "https://cdn.example.test/media")]
    public void S3_disk_encodes_root_and_path_without_network_access(string? url, string origin)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["disk:key"] = "test",
            ["disk:secret"] = "test",
            ["disk:region"] = "ap-southeast-1",
            ["disk:bucket"] = "assets",
            ["disk:root"] = "/team one/",
            ["disk:url"] = url
        }).Build();
        var disk = new Drivers.S3Driver().Create(config.GetSection("disk"), AppContext.BaseDirectory);
        Assert.Equal($"{origin}/team%20one/files/a%2Bb%23c.txt", disk.Url("/files/a+b#c.txt"));
    }

    [IntegrationFact("DOTBLAZE_TEST_S3_ENDPOINT")]
    public async Task S3_disk_against_s3_compatible_server()
    {
        var endpoint = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_S3_ENDPOINT")!;
        var root = $"disk-tests/{Guid.NewGuid():N}";
        var app = await TestApp.Create(new()
        {
            ["filesystems:disks:s3:driver"] = "s3",
            ["filesystems:disks:s3:endpoint"] = endpoint,
            ["filesystems:disks:s3:key"] = "minioadmin",
            ["filesystems:disks:s3:secret"] = "minioadmin",
            ["filesystems:disks:s3:bucket"] = "dotblaze",
            ["filesystems:disks:s3:root"] = "/" + root + "/",
            ["filesystems:disks:s3:use_path_style_endpoint"] = "true",
        });
        await app.Run(async () =>
        {
            var s3 = Storage.Disk("s3");
            const string path = "docs/hello world.txt", nested = "docs/sub/data.bin";
            try
            {
                Assert.False(await s3.Exists(path));
                await s3.Put(path, "hi");
                Assert.Equal("hi", await s3.Get(path));
                Assert.True(await s3.Exists(path));
                Assert.Equal(2, await s3.Size(path));
                Assert.Equal($"{endpoint.TrimEnd('/')}/dotblaze/{root}/docs/hello%20world.txt", s3.Url(path));
                using var http = new HttpClient();
                Assert.Equal("hi", await http.GetStringAsync(s3.TemporaryUrl(path, TimeSpan.FromMinutes(5))));

                byte[] bytes = [0, 255, 10, 128];
                using var input = new MemoryStream(bytes);
                await s3.Put(nested, input);
                Assert.True(input.CanRead);
                await using var stream = await s3.ReadStream(nested);
                var actual = new byte[bytes.Length];
                await stream.ReadExactlyAsync(actual);
                Assert.Equal(bytes, actual);
                Assert.Equal([path], await s3.Files("docs"));
                Assert.Equal([nested], await s3.Files("docs/sub"));
                await s3.DeleteDirectory("docs");
                await Files_can_be_moved_listed_and_described(s3);
            }
            finally
            {
                await s3.Delete(nested);
                await s3.Delete(path);
            }
            Assert.False(await s3.Exists(path));
            Assert.Empty(await s3.Files("docs/sub"));
        });
    }
}
