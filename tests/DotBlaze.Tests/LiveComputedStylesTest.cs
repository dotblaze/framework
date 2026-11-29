using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public sealed class LiveComputedStyleProbe : LiveComponent
{
    int evaluations;
    public int Input { get; set; } = 2;
    public int Total => Computed(() => { evaluations++; return Input * 2; });
    public int Evaluations => evaluations;
    public override string Styles => ":scope { display: block; } .title { color: red; }";
    public void Change(int input) { Input = input; ForgetComputed(nameof(Total)); }
}

[Collection("database")]
public class LiveComputedStylesTest
{
    sealed class Views : IViewRenderer
    {
        public Task<string> Render(string view, object? model = null)
        {
            var component = (LiveComputedStyleProbe)model!;
            return Task.FromResult($"<section title=\"a > b\" data-label='c > d'>{component.Total}/{component.Total}/{component.Evaluations}</section>");
        }
    }

    [Fact]
    public void Component_forwarders_use_the_caller_property_name_and_isolate_instances()
    {
        var first = new LiveComputedStyleProbe();
        var second = new LiveComputedStyleProbe { Input = 8 };
        Assert.Equal(4, first.Total);
        Assert.Equal(4, first.Total);
        Assert.Equal(1, first.Evaluations);
        Assert.Equal(16, second.Total);
        first.Change(3);
        Assert.Equal(6, first.Total);
        Assert.Equal(2, first.Evaluations);
        Assert.Equal(16, second.Total);
    }

    [Fact]
    public async Task Rendering_inserts_styles_inside_quoted_root_attributes_and_recomputes_on_updates()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var services = ServiceScope.Current;
            var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestServices = services } };
            var live = ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, new Views());
            var html = (await live.RenderTag(typeof(LiveComputedStyleProbe), null, null, false)).ToString()!;
            Assert.Contains("title=\"a > b\" data-label='c > d'><style>@scope", html);
            Assert.EndsWith("</style>4/4/1</section>", html);
            var match = Regex.Match(html, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"");
            var request = new LiveRequest(WebUtility.HtmlDecode(match.Groups[1].Value), WebUtility.HtmlDecode(match.Groups[2].Value),
                new() { ["Input"] = JsonSerializer.SerializeToElement(5) }, null);
            var snapshot = JsonDocument.Parse(request.Snapshot).RootElement;
            Assert.False(snapshot.GetProperty("data").TryGetProperty("Total", out _));
            Assert.False(snapshot.GetProperty("data").TryGetProperty("Styles", out _));
            var response = JsonSerializer.SerializeToElement(((IValueHttpResult)await live.Update(request)).Value);
            Assert.EndsWith("</style>10/10/1</section>", response.GetProperty("html").GetString());
            Assert.Contains("<style>@scope", response.GetProperty("html").GetString());
        });
    }

    [Fact]
    public void Computed_values_are_memoized_until_forgotten()
    {
        var cache = new LiveComputed();
        var calls = 0;
        int Factory() => ++calls;

        Assert.Equal(1, cache.Get(Factory, "Total"));
        Assert.Equal(1, cache.Get(Factory, "Total"));
        Assert.Equal(2, cache.Get(Factory, "Other"));
        cache.Forget("Total");
        Assert.Equal(3, cache.Get(Factory, "Total"));
        Assert.Equal(2, cache.Get(Factory, "Other"));
        cache.Forget();
        Assert.Equal(4, cache.Get(Factory, "Other"));
    }

    [Fact]
    public void Computed_nulls_are_cached_and_instances_are_independent()
    {
        var first = new LiveComputed();
        var second = new LiveComputed();
        var calls = 0;
        string? Factory() { calls++; return null; }

        Assert.Null(first.Get(Factory, "Value"));
        Assert.Null(first.Get(Factory, "Value"));
        Assert.Null(second.Get(Factory, "Value"));
        Assert.Equal(2, calls);
    }

    [Fact]
    public void Synchronous_failures_can_be_retried()
    {
        var cache = new LiveComputed();
        Assert.Throws<InvalidOperationException>(() => cache.Get<int>(() => throw new InvalidOperationException(), "Value"));
        Assert.Equal(42, cache.Get(() => 42, "Value"));
    }

    [Fact]
    public async Task Pending_and_successful_tasks_are_cached()
    {
        var cache = new LiveComputed();
        var source = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var calls = 0;
        Task<int> Factory() { calls++; return source.Task; }

        var first = cache.Get(Factory, "Value");
        Assert.Same(first, cache.Get(Factory, "Value"));
        source.SetResult(42);
        Assert.Equal(42, await first);
        Assert.Same(first, cache.Get(Factory, "Value"));
        Assert.Equal(1, calls);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Failed_and_canceled_tasks_are_evicted_on_next_access(bool cancel)
    {
        var cache = new LiveComputed();
        var source = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var first = cache.Get(() => source.Task, "Value");
        if (cancel) source.SetCanceled();
        else source.SetException(new InvalidOperationException("failed"));
        await Assert.ThrowsAnyAsync<Exception>(async () => await first);

        Assert.Equal(42, await cache.Get(() => Task.FromResult(42), "Value"));
    }

    [Fact]
    public async Task Invalidating_pending_work_does_not_let_its_failure_remove_the_replacement()
    {
        var cache = new LiveComputed();
        var source = new TaskCompletionSource<int>(TaskCreationOptions.RunContinuationsAsynchronously);
        var old = cache.Get(() => source.Task, "Value");
        cache.Forget("Value");
        var current = cache.Get(() => Task.FromResult(42), "Value");
        source.SetException(new InvalidOperationException());
        await Assert.ThrowsAsync<InvalidOperationException>(async () => await old);
        Assert.Same(current, cache.Get(() => Task.FromResult(0), "Value"));
    }

    [Theory]
    [InlineData("")]
    [InlineData(" ")]
    public void Computed_keys_must_not_be_empty(string key) =>
        Assert.Throws<ArgumentException>(() => new LiveComputed().Get(() => 1, key));

    [Fact]
    public void Styles_scope_the_root_and_stop_at_nested_components_without_rewriting_css()
    {
        const string css = ":scope { display: block; } @media (width > 20rem) { .title:hover { color: red; } }";
        Assert.Equal("<style>@scope ([live\\:id=\"parent-1\"]) to ([live\\:id]) {\n" + css + "\n}</style>",
            LiveStyles.Render("parent-1", css));
        Assert.NotEqual(LiveStyles.Render("parent-1", css), LiveStyles.Render("child-1", css));
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData(" \n ")]
    public void Empty_styles_do_not_emit_a_tag(string? css) => Assert.Equal("", LiveStyles.Render("id", css));

    [Theory]
    [InlineData("</style><script>alert(1)</script>")]
    [InlineData("/* </STYLE > */")]
    [InlineData(".x { content: '</StYlE>'; }")]
    public void Styles_reject_html_breakouts(string css) =>
        Assert.Throws<ArgumentException>(() => LiveStyles.Render("id", css));

    [Fact]
    public void Styles_escape_selector_ids_without_allowing_html_or_css_breakouts()
    {
        var style = LiveStyles.Render("x\"\\\n</style>", ":scope { color: red; }");
        Assert.StartsWith("<style>@scope ([live\\:id=\"x\\22 \\5c \\a \\3c \\2f style\\3e \"])", style);
        Assert.DoesNotContain("</style>", style[..^8]);
    }
}
