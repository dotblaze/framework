using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public sealed class LiveInlineProbe : LiveComponent
{
    public int Count { get; set; }
    public string Label { get; set; } = "<b>Clicks</b>";
    public void Increment() => Count++;
    public override string Styles => ":scope { display: block; }";

    public override LiveView Render() => Html("""
        <section>
            <span>{{ Label }}: {{ Count }}</span>
            <button type="button" live:click="Increment">+</button>
        </section>
        """);
}

public sealed class LiveDefaultViewProbe : LiveComponent
{
    public override string View => "probes/default";
}

public sealed class LiveDottedViewProbe : LiveComponent
{
    public override LiveView Render() => ViewFile("live.dotted-probe");
}

public sealed class LiveRootlessProbe : LiveComponent
{
    public override LiveView Render() => Html("just text");
}

[Collection("database")]
public class LiveRenderTest
{
    sealed class Views : IViewRenderer
    {
        public List<string> Rendered { get; } = [];

        public Task<string> Render(string view, object? model = null)
        {
            Rendered.Add(view);
            return Task.FromResult("<div>file</div>");
        }
    }

    static async Task WithLive(Func<LiveManager, Views, Task> test)
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var services = ServiceScope.Current;
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestServices = services } };
            var views = new Views();
            await test(ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, views), views);
        });
    }

    [Fact]
    public Task Inline_templates_render_with_the_component_as_data_and_update_after_actions() => WithLive(async (live, views) =>
    {
        var html = (await live.RenderTag(typeof(LiveInlineProbe), null, null, false)).ToString()!;
        Assert.StartsWith("<section live:id=", html.TrimStart());
        Assert.Contains("live:snapshot=", html);
        Assert.Contains("<style>@scope", html);
        Assert.Contains("&lt;b&gt;Clicks&lt;/b&gt;: 0", html);
        Assert.Contains("live:click=\"Increment\"", html);
        Assert.Empty(views.Rendered);

        var match = Regex.Match(html, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"");
        var request = new LiveRequest(WebUtility.HtmlDecode(match.Groups[1].Value), WebUtility.HtmlDecode(match.Groups[2].Value),
            null, [new LiveCall("Increment", null)]);
        var response = JsonSerializer.SerializeToElement(((IValueHttpResult)await live.Update(request)).Value);
        Assert.Contains("&lt;b&gt;Clicks&lt;/b&gt;: 1", response.GetProperty("html").GetString());
    });

    [Fact]
    public Task Render_defaults_to_the_View_property() => WithLive(async (live, views) =>
    {
        await live.RenderTag(typeof(LiveDefaultViewProbe), null, null, false);
        Assert.Equal(["probes/default"], views.Rendered);
    });

    [Fact]
    public Task ViewFile_accepts_blade_dot_notation() => WithLive(async (live, views) =>
    {
        await live.RenderTag(typeof(LiveDottedViewProbe), null, null, false);
        Assert.Equal(["live/dotted-probe"], views.Rendered);
    });

    [Fact]
    public Task Inline_templates_need_one_root_element() => WithLive(async (live, _) =>
    {
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() => live.RenderTag(typeof(LiveRootlessProbe), null, null, false));
        Assert.Contains("one root HTML element", error.Message);
    });

    [Theory]
    [InlineData("live.counter", "live/counter")]
    [InlineData("live/counter", "live/counter")]
    [InlineData("panel::live.page", "panel::live/page")]
    [InlineData("/Views/Panel/Live.blade.html", "/Views/Panel/Live.blade.html")]
    [InlineData("~/Views/x.cshtml", "~/Views/x.cshtml")]
    public void View_names_follow_blade_conventions(string name, string expected) =>
        Assert.Equal(expected, LiveView.File(name).Name);

    [Fact]
    public void Render_is_not_a_browser_action() =>
        Assert.DoesNotContain(LiveType.Of(typeof(LiveInlineProbe)).Actions.Keys, m => m == "Render");
}
