using System.Net;
using System.Text.Json;
using System.Text.RegularExpressions;
using DotBlaze;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

public sealed class BladeIslandProbe : LiveComponent
{
    public int Count { get; set; }
    public int OutsideReads { get; set; }
    public int IslandReads { get; set; }
    public int LazyReads { get; set; }
    [Locked] public int Locked { get; set; } = 7;
    public override string View => "blade-test/islands";
    public int ReadOutside() { OutsideReads++; return Count; }
    public int ReadIsland() { IslandReads++; return Count; }
    public int ReadLazy() { LazyReads++; return Count; }
    public void Increment() => Count++;
    public void SilentIncrement() { Count++; SkipRender(); }
}

[Collection("app")]
public class LiveIslandsTest(BladeViewsApp app) : IClassFixture<BladeViewsApp>
{
    [Fact]
    public Task Compiled_blade_islands_render_only_the_target_and_share_signed_state() => app.Run(async () =>
    {
        var services = ServiceScope.Current;
        var accessor = new HttpContextAccessor { HttpContext = new DefaultHttpContext { RequestServices = services } };
        var registry = new LiveRegistry(new AppAssembly(typeof(BladeIslandProbe).Assembly));
        var live = ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, registry);
        var html = (await live.RenderTag(typeof(BladeIslandProbe), null, null, false)).ToString()!;
        Assert.Contains("data-outside>0</p>", html);
        Assert.Contains("Loading 0", html);
        Assert.Contains("live:island-load=\"defer\"", html);
        Assert.DoesNotContain("data-lazy", html);
        Assert.DoesNotContain("data-demand", html);
        var match = Regex.Match(html, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"");
        var request = new LiveRequest(WebUtility.HtmlDecode(match.Groups[1].Value), WebUtility.HtmlDecode(match.Groups[2].Value), null, [new("Increment", null)]);
        async Task<JsonElement> Update(LiveIslandTarget? island)
        {
            var result = JsonSerializer.SerializeToElement(((IValueHttpResult)await live.Update(request with { Island = island })).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
            request = request with { Snapshot = result.GetProperty("snapshot").GetString()!, Checksum = result.GetProperty("checksum").GetString()! };
            return result;
        }
        static JsonElement Data(JsonElement result) => JsonDocument.Parse(result.GetProperty("snapshot").GetString()!).RootElement.GetProperty("data");
        var child = JsonDocument.Parse(request.Snapshot).RootElement.GetProperty("memo").GetProperty("children").EnumerateObject().Single().Value.GetProperty("Id").GetString();
        var response = await Update(new(Name: "stats"));
        Assert.Equal(JsonValueKind.Null, response.GetProperty("html").ValueKind);
        var patches = response.GetProperty("effects").GetProperty("islands");
        Assert.Equal(2, patches.GetArrayLength());
        Assert.Contains("data-stats>1</p>", patches[0].GetProperty("html").GetString());
        Assert.Contains($"<div live:id=\"{child}\"></div>", patches[0].GetProperty("html").GetString());
        Assert.Contains("live:island-preserve", patches[0].GetProperty("html").GetString());
        Assert.DoesNotContain("data-inner>", patches[0].GetProperty("html").GetString());
        Assert.Contains("data-inner-always>1</span>", patches[0].GetProperty("html").GetString());
        Assert.Equal(1, Data(response).GetProperty("OutsideReads").GetInt32());
        Assert.Equal(2, Data(response).GetProperty("IslandReads").GetInt32());
        Assert.Equal(0, Data(response).GetProperty("LazyReads").GetInt32());

        response = await Update(null);
        Assert.Contains("data-outside>2</p>", response.GetProperty("html").GetString());
        Assert.DoesNotContain("data-stats>", response.GetProperty("html").GetString());
        Assert.Equal(2, Data(response).GetProperty("IslandReads").GetInt32());

        response = await Update(new(Name: "lazy"));
        Assert.Contains("data-lazy>3</p>", response.GetProperty("effects").GetProperty("islands")[0].GetProperty("html").GetString());
        Assert.Equal(1, Data(response).GetProperty("LazyReads").GetInt32());
        response = await Update(new(Name: "on-demand", Mode: "append"));
        Assert.Equal("replace", response.GetProperty("effects").GetProperty("islands")[0].GetProperty("mode").GetString());

        Assert.Equal(child, JsonDocument.Parse(request.Snapshot).RootElement.GetProperty("memo").GetProperty("children").EnumerateObject().Single().Value.GetProperty("Id").GetString());
        response = await Update(new(Name: "stats"));
        Assert.Contains(child!, response.GetProperty("effects").GetProperty("islands")[0].GetProperty("html").GetString());
        var inner = JsonDocument.Parse(request.Snapshot).RootElement.GetProperty("memo").GetProperty("islands").EnumerateObject().Single(i => i.Value.GetProperty("Name").GetString() == "inner").Name;
        response = await Update(new(Id: inner));
        Assert.Single(response.GetProperty("effects").GetProperty("islands").EnumerateArray());
        Assert.Contains("data-inner>6</span>", response.GetProperty("effects").GetProperty("islands")[0].GetProperty("html").GetString());

        response = await Update(new(Name: "on-demand", Mode: "append"));
        Assert.Equal("append", response.GetProperty("effects").GetProperty("islands")[0].GetProperty("mode").GetString());
        request = request with { Calls = [new("SilentIncrement", null)] };
        response = await Update(new(Name: "stats"));
        Assert.Equal(JsonValueKind.Null, response.GetProperty("html").ValueKind);
        Assert.Equal(JsonValueKind.Null, response.GetProperty("effects").GetProperty("islands").ValueKind);
        Assert.Equal(8, Data(response).GetProperty("Count").GetInt32());

        await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Island = new(Name: "stats", Mode: "append") }));
        await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Island = new(Name: "forged") }));
        await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Island = new(Name: "stats", Mode: "invalid") }));
        await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Checksum = "forged", Island = new(Name: "stats") }));
        await Assert.ThrowsAsync<LiveException>(() => live.Update(request with { Island = new(Name: "stats"), Updates = new() { ["Locked"] = JsonSerializer.SerializeToElement(99) } }));
    });
}
