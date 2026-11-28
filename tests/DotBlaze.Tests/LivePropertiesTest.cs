using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Html;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public sealed class LiveFormData
{
    public string Title { get; set; } = "original";
    [Locked] public int OwnerId { get; set; } = 7;
    [System.Text.Json.Serialization.JsonInclude, Locked] public int Secret { get; private set; } = 8;
}

public sealed class LivePropertyProbe : LiveComponent
{
    public LiveFormData Form { get; set; } = new();
    public List<LiveFormData> Items { get; set; } = [new()];
    public Dictionary<string, string> Preferences { get; set; } = new() { ["Theme"] = "light" };
    public List<int> Choices { get; set; } = [];
    [Url("q", History = true)] public string Search { get; set; } = "";
    [Url("page")] public int Page { get; set; } = 1;
    [Url("enabled")] public bool Enabled { get; set; }
    public string? Changed { get; set; }
    public override Task Updated(string property) { Changed = property; return Task.CompletedTask; }
}

public sealed class LiveParentProbe : LiveComponent
{
    public string Label { get; set; } = "first";
    public int Selected { get; set; } = 1;
}

public sealed class LiveChildProbe : LiveComponent
{
    [Reactive] public string Label { get; set; } = "";
    [Modelable] public int Value { get; set; }
}

public sealed record LiveBroadcastData(long Id, string Title, string? Author);

/// <summary>Receives a forwarded broadcast, as in docs/live.md "Listening for Broadcasts".</summary>
public sealed class LiveBroadcastProbe : LiveComponent
{
    public string Latest { get; set; } = "";
    public int Refreshes { get; set; }

    [On("post-created")]
    public void Added(LiveBroadcastData post) => Latest = $"{post.Id}:{post.Title}:{post.Author}";

    [On("post-created")]
    [On("post-deleted")]
    public void Refresh() => Refreshes++;
}

[Collection("database")]
public class LivePropertiesTest
{
    sealed class Views(Func<LiveComponent, Task<string>> render) : IViewRenderer
    {
        public Task<string> Render(string view, object? model = null) => render((LiveComponent)model!);
    }

    static (LiveManager Live, HttpContext Http) Setup(string query = "", IViewRenderer? views = null)
    {
        var services = ServiceScope.Current;
        var http = new DefaultHttpContext { RequestServices = services };
        http.Request.QueryString = new QueryString(query);
        var accessor = new HttpContextAccessor { HttpContext = http };
        return (ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, views ?? new Views(_ => Task.FromResult("<div>probe</div>"))), http);
    }

    static LiveRequest[] Requests(IHtmlContent html) => Regex.Matches(html.ToString()!, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"")
        .Select(m => new LiveRequest(WebUtility.HtmlDecode(m.Groups[1].Value), WebUtility.HtmlDecode(m.Groups[2].Value), null, null)).ToArray();

    static LiveRequest Next(JsonElement response) => new(response.GetProperty("snapshot").GetString()!, response.GetProperty("checksum").GetString()!, null, null);
    static JsonElement Data(JsonElement response) => JsonDocument.Parse(response.GetProperty("snapshot").GetString()!).RootElement.GetProperty("data");
    static JsonElement Json(IResult result) => JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value);
    static Dictionary<string, JsonElement> Updates(string key, object? value) => new() { [key] = JsonSerializer.SerializeToElement(value) };

    [Fact]
    public async Task Broadcast_data_forwarded_with_Live_dispatch_reaches_typed_listeners()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, _) = Setup();
            var request = Requests(await live.RenderTag(typeof(LiveBroadcastProbe), null, null, false)).Single();
            Assert.Contains("post-created", JsonDocument.Parse(request.Snapshot).RootElement.GetProperty("memo").GetProperty("listeners").EnumerateArray().Select(x => x.GetString()));

            // What live.js sends for Live.dispatch("post-created", e) with BroadcastWith's camelCase JSON.
            var payload = JsonSerializer.SerializeToElement(new { id = 5, title = "Hello", author = "Ada" });
            var response = Json(await live.Update(request with { Calls = [new("__dispatch", [JsonSerializer.SerializeToElement("post-created"), payload])] }));
            Assert.Equal("5:Hello:Ada", Data(response).GetProperty("Latest").GetString());
            Assert.Equal(1, Data(response).GetProperty("Refreshes").GetInt32());   // every listener for the event runs

            response = Json(await live.Update(Next(response) with { Calls = [new("__dispatch", [JsonSerializer.SerializeToElement("post-deleted"), payload])] }));
            Assert.Equal(2, Data(response).GetProperty("Refreshes").GetInt32());
            Assert.Equal("5:Hello:Ada", Data(response).GetProperty("Latest").GetString());
        });
    }

    [Fact]
    public async Task Nested_bindings_are_typed_run_hooks_and_preserve_locked_fields()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, _) = Setup();
            var request = Requests(await live.RenderTag(typeof(LivePropertyProbe), null, null, false)).Single();
            var response = Json(await live.Update(request with { Updates = new()
            {
                ["Form.Title"] = JsonSerializer.SerializeToElement("changed"),
                ["Items.0.Title"] = JsonSerializer.SerializeToElement("row"),
                ["Preferences.Theme"] = JsonSerializer.SerializeToElement("dark"),
                ["Choices"] = JsonSerializer.SerializeToElement(new[] { "1", "3" }),
            } }));
            Assert.Equal("changed", Data(response).GetProperty("Form").GetProperty("title").GetString());
            Assert.Equal(7, Data(response).GetProperty("Form").GetProperty("ownerId").GetInt32());
            Assert.Equal("row", Data(response).GetProperty("Items")[0].GetProperty("title").GetString());
            Assert.Equal("dark", Data(response).GetProperty("Preferences").GetProperty("Theme").GetString());
            Assert.Equal(3, Data(response).GetProperty("Choices")[1].GetInt32());
            request = Next(response);
            response = Json(await live.Update(request with { Updates = Updates("Form.Title", "hook") }));
            Assert.Equal("Form.Title", Data(response).GetProperty("Changed").GetString());

            foreach (var (path, value) in new (string, object)[]
            {
                ("Form.OwnerId", 99), ("Form", new { Title = "x", OwnerId = 99 }),
                ("Form", new { Title = "x", OwnerId = 7, Secret = 99 }),
                ("Items.0.OwnerId", 99), ("Items", Array.Empty<LiveFormData>()),
            })
                Assert.Equal(403, (await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Updates = Updates(path, value) }))).Status);
            foreach (var path in new[] { "Items.5.Title", "Form.Missing", "Form.__proto__.Title" })
                Assert.Equal(400, (await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Updates = Updates(path, "x") }))).Status);
            response = Json(await live.Update(request with { Updates = Updates("Page", "not a number") }));
            Assert.Equal(1, Data(response).GetProperty("Page").GetInt32());
            Assert.Contains("invalid", response.GetProperty("snapshot").GetString());
        });
    }

    [Fact]
    public async Task Url_properties_load_query_values_and_keep_their_original_defaults()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, _) = Setup("?q=hello&page=3&enabled=true");
            var request = Requests(await live.RenderTag(typeof(LivePropertyProbe), null, null, false)).Single();
            var root = JsonDocument.Parse(request.Snapshot).RootElement;
            Assert.Equal("hello", root.GetProperty("data").GetProperty("Search").GetString());
            Assert.Equal(3, root.GetProperty("data").GetProperty("Page").GetInt32());
            Assert.True(root.GetProperty("data").GetProperty("Enabled").GetBoolean());
            Assert.Equal(1, root.GetProperty("memo").GetProperty("url").GetProperty("Page").GetProperty("defaultValue").GetInt32());
            var response = Json(await live.Update(request with { Updates = Updates("Page", 4) }));
            root = JsonDocument.Parse(Next(response).Snapshot).RootElement;
            Assert.Equal("q", root.GetProperty("memo").GetProperty("url").GetProperty("Search").GetProperty("name").GetString());
            Assert.True(root.GetProperty("memo").GetProperty("url").GetProperty("Search").GetProperty("history").GetBoolean());
            Assert.Equal(1, root.GetProperty("memo").GetProperty("urlDefaults").GetProperty("Page").GetInt32());
        });
    }

    [Fact]
    public async Task Reactive_child_updates_are_signed_and_modelable_binding_survives_requests()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            LiveManager live = null!;
            var views = new Views(async component => component is LiveParentProbe parent
                ? "<section>" + await live.RenderTag(typeof(LiveChildProbe), new { parent.Label }, "child", false, "Selected") + "</section>"
                : "<div>child</div>");
            (live, _) = Setup(views: views);
            var initial = Requests(await live.RenderTag(typeof(LiveParentProbe), null, null, false));
            var parent = initial[0];
            var child = initial[1];
            var response = Json(await live.Update(parent with { Updates = new()
            {
                ["Label"] = JsonSerializer.SerializeToElement("second"), ["Selected"] = JsonSerializer.SerializeToElement(8),
            } }));
            var props = JsonDocument.Parse(WebUtility.HtmlDecode(Regex.Match(response.GetProperty("html").GetString()!, "live:props=\"([^\"]*)\"").Groups[1].Value)).RootElement;
            var token = props.GetProperty("token").GetString()!;
            response = Json(await live.Update(child with { Parent = token }));
            Assert.Equal("second", Data(response).GetProperty("Label").GetString());
            Assert.Equal(8, Data(response).GetProperty("Value").GetInt32());
            child = Next(response);
            Assert.Equal(403, (await Assert.ThrowsAsync<LiveException>(() => live.Update(child with { Updates = Updates("Label", "forged") }))).Status);
            Assert.Equal(403, (await Assert.ThrowsAsync<LiveException>(() => live.Update(child with { Parent = token + "invalid" }))).Status);
            var stranger = Requests(await live.RenderTag(typeof(LiveChildProbe), null, null, false)).Single();
            Assert.Equal(403, (await Assert.ThrowsAsync<LiveException>(() => live.Update(stranger with { Parent = token }))).Status);
            response = Json(await live.Update(child with { Updates = Updates("Value", 10) }));
            Assert.Equal(10, Data(response).GetProperty("Value").GetInt32());
            var model = JsonDocument.Parse(Next(response).Snapshot).RootElement.GetProperty("memo").GetProperty("model");
            Assert.Equal("Selected", model.GetProperty("Property").GetString());
            Assert.Equal("Value", model.GetProperty("ChildProperty").GetString());
        });
    }
}
