using System.Text;
using Microsoft.AspNetCore.Http;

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

    /// <summary>Runs only when an S3-compatible server is available (DOTBLAZE_TEST_S3_ENDPOINT, e.g. moto or MinIO); otherwise passes without checking.</summary>
    [Fact]
    public async Task S3_disk_against_s3_compatible_server()
    {
        var endpoint = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_S3_ENDPOINT");
        if (endpoint is null) return;

        var app = await TestApp.Create(new()
        {
            ["filesystems:disks:s3:driver"] = "s3",
            ["filesystems:disks:s3:endpoint"] = endpoint,
            ["filesystems:disks:s3:key"] = "minioadmin",
            ["filesystems:disks:s3:secret"] = "minioadmin",
            ["filesystems:disks:s3:bucket"] = "dotblaze",
            ["filesystems:disks:s3:use_path_style_endpoint"] = "true",
        });
        await app.Run(async () =>
        {
            var s3 = Storage.Disk("s3");
            await s3.Put("docs/hello.txt", "hi");
            Assert.Equal("hi", await s3.Get("docs/hello.txt"));
            Assert.True(await s3.Exists("docs/hello.txt"));
            Assert.Equal(["docs/hello.txt"], await s3.Files("docs"));
            Assert.Equal("hi", await new HttpClient().GetStringAsync(s3.TemporaryUrl("docs/hello.txt", TimeSpan.FromMinutes(5))));
            await s3.Delete("docs/hello.txt");
            Assert.False(await s3.Exists("docs/hello.txt"));
        });
    }
}
