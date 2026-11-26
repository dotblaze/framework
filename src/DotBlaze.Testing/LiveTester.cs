using System.Net;
using System.Net.Http.Json;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace DotBlaze.Testing;

/// <summary>
/// Drives a live component the way the browser does (Livewire's <c>Livewire::test</c>): it reads the component's snapshot
/// from a page, then sends updates and action calls to <c>/_live/update</c>.
/// <code>
/// var counter = await app.Client().Live("/", "counter");
/// await counter.Call("Increment");
/// counter.AssertSet("Count", 1).AssertSee("1");
/// </code>
/// </summary>
public sealed partial class LiveTester
{
    readonly TestClient client;
    readonly string token;

    LiveTester(TestClient client, string token, string snapshot, string checksum)
    {
        this.client = client;
        this.token = token;
        Snapshot = snapshot;
        Checksum = checksum;
    }

    public string Snapshot { get; private set; }
    public string Checksum { get; private set; }
    /// <summary>The component's HTML after the last update (empty until the first one).</summary>
    public string Html { get; private set; } = "";
    /// <summary>The effects of the last update: <c>redirect</c> and <c>dispatches</c>.</summary>
    public JsonElement Effects { get; private set; }
    /// <summary>The status code of the last update.</summary>
    public int Status { get; private set; } = 200;

    /// <summary>The component's public properties, as JSON.</summary>
    public JsonNode Data => JsonNode.Parse(Snapshot)!["data"]!;
    public JsonNode Memo => JsonNode.Parse(Snapshot)!["memo"]!;

    /// <summary>Every live component on the page, in order.</summary>
    public static async Task<List<LiveTester>> On(TestClient client, string page)
    {
        var response = await client.Get(page);
        response.AssertOk();
        var token = WebUtility.HtmlDecode(Token().Match(response.Body).Groups[1].Value);
        if (token.Length == 0) throw new AssertionFailedException($"No @Live.Scripts() on {page}.");
        return SnapshotAttributes().Matches(response.Body)
            .Select(m => new LiveTester(client, token, WebUtility.HtmlDecode(m.Groups[1].Value), WebUtility.HtmlDecode(m.Groups[2].Value)))
            .ToList();
    }

    public static async Task<LiveTester> Find(TestClient client, string page, string name) =>
        (await On(client, page)).FirstOrDefault(c => (string?)c.Memo["name"] == name)
        ?? throw new AssertionFailedException($"No '{name}' component on {page}.");

    // ---- interactions ----

    /// <summary>Call an action, like <c>live:click="Save"</c>.</summary>
    public Task<LiveTester> Call(string method, params object?[] args) => Send(null, (method, args));

    /// <summary>Set properties, like typing into <c>live:model</c> fields, then re-render.</summary>
    public Task<LiveTester> Set(object updates) => Send(updates);

    /// <summary>Set properties and call actions in one request.</summary>
    public async Task<LiveTester> Send(object? updates, params (string Method, object?[] Args)[] calls)
    {
        var request = new HttpRequestMessage(HttpMethod.Post, "/_live/update")
        {
            Content = JsonContent.Create(new
            {
                snapshot = Snapshot,
                checksum = Checksum,
                updates = updates ?? new { },
                calls = calls.Select(c => new { method = c.Method, @params = c.Args }),
            }),
        };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await client.Http.SendAsync(request);
        Status = (int)response.StatusCode;
        if (!response.IsSuccessStatusCode) return this;

        var json = await response.Content.ReadFromJsonAsync<JsonElement>();
        Effects = json.GetProperty("effects");
        if (!json.TryGetProperty("snapshot", out var snapshot)) return this;   // the page's middleware redirected
        Snapshot = snapshot.GetString()!;
        Checksum = json.GetProperty("checksum").GetString()!;
        Html = json.GetProperty("html").GetString() ?? Html;
        return this;
    }

    /// <summary>Upload a file for a <c>LiveFile</c> property; returns the token to <see cref="Set"/> on it.</summary>
    public async Task<string> Upload(string fileName, byte[] content, string contentType)
    {
        var form = new MultipartFormDataContent();
        var file = new ByteArrayContent(content);
        file.Headers.ContentType = new(contentType);
        form.Add(file, "files", fileName);
        form.Add(new StringContent(Snapshot), "snapshot");
        form.Add(new StringContent(Checksum), "checksum");
        var request = new HttpRequestMessage(HttpMethod.Post, "/_live/upload") { Content = form };
        request.Headers.Add("RequestVerificationToken", token);
        var response = await client.Http.SendAsync(request);
        if (!response.IsSuccessStatusCode) throw new AssertionFailedException($"Upload failed with {(int)response.StatusCode}: {await response.Content.ReadAsStringAsync()}");
        return (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("tokens")[0].GetString()!;
    }

    // ---- assertions ----

    /// <summary>A public property has this value (compared as JSON).</summary>
    public LiveTester AssertSet(string property, object? value)
    {
        var actual = Data[property];
        var want = JsonSerializer.SerializeToNode(value);
        return JsonNode.DeepEquals(actual, want) ? this : Fail($"Expected {property} to be {want?.ToJsonString() ?? "null"} but it is {actual?.ToJsonString() ?? "null"}.");
    }

    public LiveTester AssertSee(string text) =>
        Html.Contains(HtmlEncoder.Default.Encode(text)) ? this : Fail($"Expected to see [{text}] in the component.\n{Html}");

    public LiveTester AssertDontSee(string text) =>
        !Html.Contains(HtmlEncoder.Default.Encode(text)) ? this : Fail($"Did not expect to see [{text}] in the component.");

    /// <summary>The component has validation errors for these fields (they show in its memo).</summary>
    public LiveTester AssertHasErrors(params string[] fields)
    {
        var errors = Memo["errors"]?.AsObject().Select(p => p.Key).ToHashSet(StringComparer.OrdinalIgnoreCase) ?? [];
        if (fields.Length == 0) return errors.Count > 0 ? this : Fail("Expected validation errors, but there are none.");
        var missing = fields.Where(f => !errors.Contains(f)).ToList();
        return missing.Count == 0 ? this : Fail($"Expected validation errors for [{string.Join(", ", missing)}].");
    }

    public LiveTester AssertHasNoErrors()
    {
        var errors = Memo["errors"]?.AsObject();
        return errors is null || errors.Count == 0 ? this : Fail($"Expected no validation errors, but there are: {errors.ToJsonString()}.");
    }

    public LiveTester AssertRedirect(string? uri = null)
    {
        var redirect = Effects.ValueKind == JsonValueKind.Object && Effects.TryGetProperty("redirect", out var r) ? r.GetString() : null;
        if (redirect is null) return Fail("Expected the component to redirect.");
        return uri is null || redirect == uri ? this : Fail($"Expected a redirect to [{uri}] but it redirects to [{redirect}].");
    }

    public LiveTester AssertDispatched(string eventName)
    {
        var names = Effects.ValueKind == JsonValueKind.Object && Effects.TryGetProperty("dispatches", out var d)
            ? d.EnumerateArray().Select(e => e.GetProperty("name").GetString()).ToList()
            : [];
        return names.Contains(eventName) ? this : Fail($"Expected the event [{eventName}] to be dispatched; dispatched: [{string.Join(", ", names)}].");
    }

    public LiveTester AssertStatus(int status) => Status == status ? this : Fail($"Expected the update to answer {status} but it answered {Status}.");

    LiveTester Fail(string message) => throw new AssertionFailedException(message);

    [GeneratedRegex("<meta name=\"live-token\" content=\"([^\"]+)\"")]
    private static partial Regex Token();

    [GeneratedRegex("live:snapshot=\"([^\"]*)\" live:checksum=\"([^\"]*)\"")]
    private static partial Regex SnapshotAttributes();
}
