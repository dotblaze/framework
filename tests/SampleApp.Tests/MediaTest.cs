using System.Text.Encodings.Web;
using System.Text.Json;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel;
using DotBlaze.Support.Media;
using DotBlaze.Widgets;
using Microsoft.AspNetCore.Html;

namespace SampleApp.Tests;

public sealed class MediaTest
{
    [Theory]
    [InlineData("javascript:alert(1)")]
    [InlineData("data:text/html,hello")]
    [InlineData("//outside.test/file")]
    [InlineData("/\\outside.test/file")]
    [InlineData("https://user:pass@example.test/file")]
    [InlineData("https://example.test/\nfile")]
    [InlineData(" file.png")]
    [InlineData("file:///etc/passwd")]
    public void Unsafe_urls_are_rejected(string url) => Assert.Throws<ArgumentException>(() => new MediaItem { Url = url }.Validate());

    [Theory]
    [InlineData("../private/file")]
    [InlineData("/etc/passwd")]
    [InlineData("a/../b")]
    [InlineData("a\\b")]
    [InlineData("%2e%2e/file")]
    [InlineData("https://example.test/file")]
    public void Unsafe_storage_paths_are_rejected(string path) => Assert.Throws<ArgumentException>(() => new MediaItem { Path = path }.Validate());

    [Theory]
    [InlineData("image/png", "image")]
    [InlineData("video/mp4", "video")]
    [InlineData("audio/mpeg", "audio")]
    [InlineData("application/pdf", "pdf")]
    [InlineData("text/plain; charset=utf-8", "text")]
    [InlineData("text/html", "file")]
    [InlineData("image/svg+xml", "file")]
    [InlineData("application/zip", "file")]
    [InlineData(null, "file")]
    public void Only_supported_mime_types_are_previewed(string? mime, string kind) =>
        Assert.Equal(kind, new MediaItem { Url = "/file", MimeType = mime }.Kind);

    [Fact]
    public async Task Typed_json_and_widget_state_share_validation()
    {
        var item = new MediaItem { Url = "/file.png", Name = "Photo", MimeType = "image/png" };
        var json = JsonSerializer.Serialize(new[] { item });
        Assert.Equal(item, Assert.Single(MediaItems.Read(json)));
        Assert.Equal(item, Assert.Single(MediaItems.Read(JsonDocument.Parse(json).RootElement)));
        Assert.Equal(item, Assert.Single(MediaItems.Read(new[] { item })));
        var entry = MediaEntry.Make("Files").State(_ => new[] { item });
        Assert.Equal(item, Assert.Single(entry.Media(entry.State(new object()))));
        var widget = new TestWidget(); await widget.Load();
        Assert.Single(widget.Items);
        Assert.Empty(MediaItems.Read(null));
        Assert.Throws<ArgumentException>(() => MediaItems.Read("[null]"));
        Assert.Throws<ArgumentException>(() => MediaItems.Read("{}"));
        Assert.Throws<ArgumentException>(() => MediaItems.Read(new string(' ', 1_000_001)));
        Assert.Throws<ArgumentException>(() => MediaItems.Read(Enumerable.Repeat(item, 201)));
        Assert.Throws<ArgumentException>(() => new MediaItem { Url = "/a", Path = "b" }.Validate());
        Assert.Throws<ArgumentException>(() => new MediaItem { Url = "/a", ThumbnailUrl = "javascript:alert(1)" }.Validate());
        Assert.Throws<ArgumentException>(() => new MediaItem { Url = "/a", Size = -1 }.Validate());
    }

    [Fact]
    public void Renderer_escapes_names_captions_and_json_and_handles_empty_state()
    {
        var html = Render(MediaViews.Gallery([new() { Url = "/a?x=1&y=2", Name = "<img src=x onerror=alert(1)>", Caption = "</a><script>alert(1)</script>" }]));
        Assert.DoesNotContain("<script>", html); Assert.DoesNotContain("<img src=x", html);
        Assert.Contains("&lt;img", html); Assert.Contains("data-media-item", html);
        Assert.Contains("No files.", Render(MediaViews.Gallery([])));
        var entry = MediaEntry.Make("Files").Placeholder("No attachments");
        Assert.Contains("No attachments", Render(MediaViews.Entry(new(entry, SchemaView.ForRecord([entry], new { Files = (object?)null })))));
    }

    static string Render(IHtmlContent content) { using var writer = new StringWriter(); content.WriteTo(writer, HtmlEncoder.Default); return writer.ToString(); }
    sealed class TestWidget : MediaWidget
    {
        public override Task<IReadOnlyList<MediaItem>> GetItems() => Task.FromResult<IReadOnlyList<MediaItem>>([new() { Url = "/file" }]);
    }
}

[Collection("app")]
public sealed class PanelMediaTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Sample_renders_widget_and_infolist_and_standalone_media()
    {
        var browser = await app.SignUp("media-gallery@example.test");
        var html = await browser.GetStringAsync("/admin/media-gallery");
        Assert.Contains("fi-wi-media", html);
        Assert.Contains("fi-in-entry-media", html);
        Assert.Contains("Landscape.png", html);
        Assert.Equal(14, html.Split("data-media-item=").Length - 1);
        var standalone = await browser.GetStringAsync("/components");
        Assert.Contains("fi-wi-media", standalone);
        Assert.Contains("fi-in-entry-media", standalone);
    }
}
