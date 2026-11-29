using System.Net;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging.Abstractions;

namespace DotBlaze.Tests;

public sealed class LiveEffectsProbe : LiveComponent
{
    public int Count { get; set; }
    public void Export() => Download(Encoding.UTF8.GetBytes("name,value\nitem,3"), "report.csv", "text/csv");
    public void InvalidName() => Download([], "../secret.txt");
    public void Oversize() => Download(new byte[10 * 1024 * 1024 + 1], "large.bin");
    public void InvalidType() => Download([], "file", "text/plain\r\nX-Test: value");
    public async Task Produce()
    {
        await Stream("output", "first", replace: true);
        await Stream("output", "<second>");
        Count++;
    }
    internal static TaskCompletionSource? FirstChunk;
    internal static TaskCompletionSource? Continue;
    public async Task PauseAfterChunk()
    {
        await Stream("output", "first");
        FirstChunk!.SetResult();
        await Continue!.Task;
        Count++;
    }
    public async Task FailAfterChunk()
    {
        await Stream("output", "partial");
        throw new InvalidOperationException("server-secret");
    }
}

[Collection("database")]
public class LiveEffectsTest
{
    sealed class Views : IViewRenderer
    {
        public Task<string> Render(string view, object? model = null) => Task.FromResult("<div><p live:stream=\"output\"></p></div>");
    }

    static async Task<(LiveManager Live, HttpContext Http, LiveRequest Request)> Setup(string action)
    {
        var services = ServiceScope.Current;
        var http = new DefaultHttpContext { RequestServices = services };
        http.Response.Body = new MemoryStream();
        var accessor = new HttpContextAccessor { HttpContext = http };
        var live = ActivatorUtilities.CreateInstance<LiveManager>(services, accessor, new Views());
        var markup = (await live.RenderTag(typeof(LiveEffectsProbe), null, null, false)).ToString()!;
        var match = Regex.Match(markup, "live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"");
        var request = new LiveRequest(WebUtility.HtmlDecode(match.Groups[1].Value), WebUtility.HtmlDecode(match.Groups[2].Value), null, [new(action, [])]);
        return (live, http, request);
    }

    static JsonElement Json(IResult result) => JsonSerializer.SerializeToElement(((IValueHttpResult)result).Value, new JsonSerializerOptions(JsonSerializerDefaults.Web));
    static string Body(HttpContext http) => Encoding.UTF8.GetString(((MemoryStream)http.Response.Body).ToArray());

    [Fact]
    public async Task Download_is_an_effect_not_snapshot_state()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("Export");
            new HttpContextAccessor().HttpContext = http;
            var response = Json(await live.Update(request));
            var download = response.GetProperty("effects").GetProperty("download");
            Assert.Equal("report.csv", download.GetProperty("name").GetString());
            Assert.Equal("text/csv", download.GetProperty("contentType").GetString());
            Assert.Equal("name,value\nitem,3", Encoding.UTF8.GetString(Convert.FromBase64String(download.GetProperty("content").GetString()!)));
            Assert.DoesNotContain("report.csv", response.GetProperty("snapshot").GetString());
        });
    }

    [Theory]
    [InlineData("InvalidName")]
    [InlineData("Oversize")]
    [InlineData("InvalidType")]
    public async Task Invalid_downloads_fail_without_leaking_internal_errors(string action)
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup(action);
            new HttpContextAccessor().HttpContext = http;
            var result = await LiveStreaming.Update(http, live, request, NullLogger.Instance);
            Assert.Equal(500, ((IStatusCodeHttpResult)result).StatusCode);
            Assert.Equal("The component update failed.", Json(result).GetProperty("message").GetString());
            Assert.Empty(Body(http));
        });
    }

    [Theory]
    [InlineData("Computed")]
    [InlineData("ForgetComputed")]
    [InlineData("Download")]
    [InlineData("Stream")]
    public async Task Helpers_are_not_browser_actions(string method)
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup(method);
            new HttpContextAccessor().HttpContext = http;
            Assert.Equal(404, (await Assert.ThrowsAsync<LiveException>(() => live.Update(request))).Status);
        });
    }

    [Fact]
    public async Task Streaming_flushes_frames_then_sends_final_signed_snapshot()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("Produce");
            new HttpContextAccessor().HttpContext = http;
            await LiveStreaming.Update(http, live, request, NullLogger.Instance);
            Assert.StartsWith("application/x-ndjson", http.Response.ContentType);
            Assert.Equal("no-store", http.Response.Headers.CacheControl);
            var lines = Body(http).Split('\n', StringSplitOptions.RemoveEmptyEntries).Select(s => JsonDocument.Parse(s).RootElement).ToArray();
            Assert.Equal(3, lines.Length);
            Assert.True(lines[0].GetProperty("stream").GetProperty("replace").GetBoolean());
            Assert.Equal("<second>", lines[1].GetProperty("stream").GetProperty("content").GetString());
            Assert.False(lines[1].GetProperty("stream").GetProperty("html").GetBoolean());
            var result = lines[2].GetProperty("result");
            var snapshot = live.Verify(result.GetProperty("snapshot").GetString()!, result.GetProperty("checksum").GetString()!);
            Assert.Equal(1, snapshot["data"]!["Count"]!.GetValue<int>());
            Assert.Empty(result.GetProperty("effects").GetProperty("streams").EnumerateArray());
        });
    }

    [Fact]
    public async Task Batch_compatible_updates_buffer_streams_and_reject_forged_snapshots()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("Produce");
            new HttpContextAccessor().HttpContext = http;
            var result = Json(await live.Update(request));
            Assert.Equal(2, result.GetProperty("effects").GetProperty("streams").GetArrayLength());
            var refused = await LiveStreaming.Update(http, live, request with { Checksum = "forged" }, NullLogger.Instance);
            Assert.Equal(403, ((IStatusCodeHttpResult)refused).StatusCode);
            Assert.Empty(Body(http));
        });
    }

    [Fact]
    public async Task A_chunk_is_written_while_the_action_is_still_running()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("PauseAfterChunk");
            new HttpContextAccessor().HttpContext = http;
            LiveEffectsProbe.FirstChunk = new(TaskCreationOptions.RunContinuationsAsynchronously);
            LiveEffectsProbe.Continue = new(TaskCreationOptions.RunContinuationsAsynchronously);
            var update = LiveStreaming.Update(http, live, request, NullLogger.Instance);
            try
            {
                await LiveEffectsProbe.FirstChunk.Task.WaitAsync(TimeSpan.FromSeconds(5));
                Assert.False(update.IsCompleted);
                Assert.Contains("first", Body(http));
                Assert.DoesNotContain("snapshot", Body(http));
            }
            finally { LiveEffectsProbe.Continue.TrySetResult(); }
            await update;
            Assert.Contains("snapshot", Body(http));
        });
    }

    [Fact]
    public async Task Streaming_negotiation_without_frames_preserves_normal_json_download_response()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("Export");
            new HttpContextAccessor().HttpContext = http;
            var result = await LiveStreaming.Update(http, live, request, NullLogger.Instance);
            Assert.Equal("report.csv", Json(result).GetProperty("effects").GetProperty("download").GetProperty("name").GetString());
            Assert.Empty(Body(http));
        });
    }

    [Fact]
    public async Task Disconnected_streams_propagate_cancellation_instead_of_emitting_an_error_frame()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("Produce");
            new HttpContextAccessor().HttpContext = http;
            http.RequestAborted = new CancellationToken(canceled: true);
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => LiveStreaming.Update(http, live, request, NullLogger.Instance));
            Assert.Empty(Body(http));
        });
    }

    [Fact]
    public async Task Stream_errors_have_a_terminal_frame_without_a_new_snapshot_or_exception_details()
    {
        var app = await TestApp.Create();
        await app.Run(async () =>
        {
            var (live, http, request) = await Setup("FailAfterChunk");
            new HttpContextAccessor().HttpContext = http;
            await LiveStreaming.Update(http, live, request, NullLogger.Instance);
            var lines = Body(http).Split('\n', StringSplitOptions.RemoveEmptyEntries);
            Assert.Equal(2, lines.Length);
            Assert.Equal(500, JsonDocument.Parse(lines[1]).RootElement.GetProperty("error").GetProperty("status").GetInt32());
            Assert.DoesNotContain("server-secret", Body(http));
            Assert.DoesNotContain("snapshot", Body(http));
        });
    }
}
