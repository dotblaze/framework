using System.Net;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Testing;

/// <summary>A response in a test, with Laravel's response assertions. Every assertion returns the response, so they chain.</summary>
public sealed partial class TestResponse
{
    readonly IServiceProvider services;
    readonly Func<Func<Task>, Task> run;
    IDictionary<string, object?>? flash;

    TestResponse(HttpResponseMessage response, string body, IServiceProvider services, Func<Func<Task>, Task> run)
    {
        Response = response;
        Body = body;
        this.services = services;
        this.run = run;
    }

    internal static async Task<TestResponse> Read(HttpResponseMessage response, IServiceProvider services, Func<Func<Task>, Task> run) =>
        new(response, await response.Content.ReadAsStringAsync(), services, run);

    public HttpResponseMessage Response { get; }
    public int Status => (int)Response.StatusCode;
    public string Body { get; }
    public string? Location => Response.Headers.Location?.ToString();

    /// <summary>The body parsed as JSON.</summary>
    public JsonNode? Json() => JsonNode.Parse(Body);

    /// <summary>The body deserialized to <typeparamref name="T"/> (web defaults: camelCase).</summary>
    public T? Json<T>() => JsonSerializer.Deserialize<T>(Body, JsonSerializerOptions.Web);

    /// <summary>The flash data (TempData) this response stored for the next request.</summary>
    public IDictionary<string, object?> Session => flash ??= LoadFlash();

    // ---- status ----

    public TestResponse AssertStatus(int expected) =>
        Status == expected ? this : Fail($"Expected response status code [{expected}] but received {Status}.");

    public TestResponse AssertOk() => AssertStatus(200);
    public TestResponse AssertCreated() => AssertStatus(201);
    public TestResponse AssertNoContent() => AssertStatus(204);
    public TestResponse AssertBadRequest() => AssertStatus(400);
    public TestResponse AssertUnauthorized() => AssertStatus(401);
    public TestResponse AssertForbidden() => AssertStatus(403);
    public TestResponse AssertNotFound() => AssertStatus(404);
    public TestResponse AssertMethodNotAllowed() => AssertStatus(405);
    public TestResponse AssertUnprocessable() => AssertStatus(422);
    public TestResponse AssertTooManyRequests() => AssertStatus(429);
    public TestResponse AssertServerError() => Status >= 500 ? this : Fail($"Expected a server error but received {Status}.");
    public TestResponse AssertSuccessful() => Status is >= 200 and < 300 ? this : Fail($"Expected a successful status code but received {Status}.");

    // ---- redirects ----

    /// <summary>A redirect (3xx), optionally to <paramref name="uri"/> (path and query, or absolute).</summary>
    public TestResponse AssertRedirect(string? uri = null)
    {
        if (Status is < 300 or >= 400) return Fail($"Expected a redirect but received {Status}.");
        if (uri is not null && Normalize(Location) != Normalize(uri)) return Fail($"Expected a redirect to [{uri}] but it redirects to [{Location}].");
        return this;
    }

    public TestResponse AssertRedirectContains(string part) =>
        AssertRedirect().Location?.Contains(part) == true ? this : Fail($"Expected the redirect [{Location}] to contain [{part}].");

    public TestResponse AssertRedirectToRoute(string name, object? values = null)
    {
        string url = "";
        run(() => { url = URL.Route(name, values, absolute: false); return Task.CompletedTask; }).GetAwaiter().GetResult();
        return AssertRedirect(url);
    }

    static string? Normalize(string? uri) =>
        uri is null ? null : Uri.TryCreate(uri, UriKind.Absolute, out var a) && a.Scheme.StartsWith("http") ? a.PathAndQuery : uri;

    // ---- content ----

    /// <summary>The body contains <paramref name="text"/>, HTML-encoded like Razor output unless <paramref name="escape"/> is false.</summary>
    public TestResponse AssertSee(string text, bool escape = true) =>
        Body.Contains(escape ? HtmlEncoder.Default.Encode(text) : text) ? this : Fail($"Expected to see [{text}] in the response.\n{Excerpt()}");

    public TestResponse AssertDontSee(string text, bool escape = true) =>
        !Body.Contains(escape ? HtmlEncoder.Default.Encode(text) : text) ? this : Fail($"Did not expect to see [{text}] in the response.");

    /// <summary>The text of the page (tags removed, entities decoded) contains <paramref name="text"/>.</summary>
    public TestResponse AssertSeeText(string text) =>
        PlainText().Contains(text) ? this : Fail($"Expected to see the text [{text}] in the response.\n{Excerpt()}");

    public TestResponse AssertDontSeeText(string text) =>
        !PlainText().Contains(text) ? this : Fail($"Did not expect to see the text [{text}] in the response.");

    public TestResponse AssertSeeInOrder(params string[] texts)
    {
        var at = 0;
        foreach (var text in texts)
        {
            var next = Body.IndexOf(HtmlEncoder.Default.Encode(text), at, StringComparison.Ordinal);
            if (next < 0) return Fail($"Expected to see [{text}] after the previous values, in order: [{string.Join("], [", texts)}].");
            at = next + text.Length;
        }
        return this;
    }

    string PlainText() => WebUtility.HtmlDecode(Tags().Replace(Body, " "));

    [GeneratedRegex("<[^>]+>")]
    private static partial Regex Tags();

    // ---- headers and cookies ----

    public TestResponse AssertHeader(string name, string? value = null)
    {
        var values = Response.Headers.TryGetValues(name, out var h) ? h : Response.Content.Headers.TryGetValues(name, out var c) ? c : null;
        if (values is null) return Fail($"Expected the header [{name}] in the response.");
        if (value is not null && !values.Contains(value)) return Fail($"Expected the header [{name}] to be [{value}] but it is [{string.Join(", ", values)}].");
        return this;
    }

    public TestResponse AssertHeaderMissing(string name) =>
        Response.Headers.Contains(name) || Response.Content.Headers.Contains(name) ? Fail($"Did not expect the header [{name}].") : this;

    public TestResponse AssertCookie(string name) =>
        SetCookies().ContainsKey(name) ? this : Fail($"Expected the cookie [{name}] to be set.");

    public TestResponse AssertCookieMissing(string name) =>
        SetCookies().ContainsKey(name) ? Fail($"Did not expect the cookie [{name}] to be set.") : this;

    Dictionary<string, string> SetCookies() =>
        (Response.Headers.TryGetValues("Set-Cookie", out var values) ? values : [])
        .Select(c => c.Split(';')[0].Split('=', 2))
        .GroupBy(p => p[0]).ToDictionary(g => g.Key, g => g.Last().ElementAtOrDefault(1) ?? "");

    // ---- JSON ----

    /// <summary>The JSON body contains <paramref name="expected"/> (a subset: other properties may exist). Property names are camelCase, like the response.</summary>
    public TestResponse AssertJson(object expected)
    {
        var want = JsonSerializer.SerializeToNode(expected, JsonSerializerOptions.Web);
        return Contains(Json(), want) ? this : Fail($"Expected the JSON to contain {want?.ToJsonString()}.\nActual: {Body}");
    }

    /// <summary>The value at a dotted path equals <paramref name="expected"/>: <c>.AssertJsonPath("items.0.title", "Hello")</c>.</summary>
    public TestResponse AssertJsonPath(string path, object? expected)
    {
        var actual = Path(path);
        var want = JsonSerializer.SerializeToNode(expected, JsonSerializerOptions.Web);
        return JsonNode.DeepEquals(actual, want) ? this : Fail($"Expected [{path}] to be {want?.ToJsonString() ?? "null"} but it is {actual?.ToJsonString() ?? "missing"}.");
    }

    /// <summary>The array at <paramref name="path"/> (or the root) has <paramref name="count"/> items.</summary>
    public TestResponse AssertJsonCount(int count, string? path = null)
    {
        var node = path is null ? Json() : Path(path);
        return node is JsonArray array && array.Count == count ? this : Fail($"Expected [{path ?? "root"}] to have {count} items but it has {(node as JsonArray)?.Count.ToString() ?? "none"}.");
    }

    public TestResponse AssertJsonMissingPath(string path) => Path(path) is null ? this : Fail($"Did not expect [{path}] in the JSON.");

    JsonNode? Path(string path)
    {
        var node = Json();
        foreach (var part in path.Split('.'))
        {
            node = node switch
            {
                JsonArray array when int.TryParse(part, out var i) => i < array.Count ? array[i] : null,
                JsonObject obj => obj.FirstOrDefault(p => string.Equals(p.Key, part, StringComparison.OrdinalIgnoreCase)).Value,
                _ => null,
            };
            if (node is null) return null;
        }
        return node;
    }

    static bool Contains(JsonNode? actual, JsonNode? expected) => (actual, expected) switch
    {
        (JsonObject a, JsonObject e) => e.All(p => a.FirstOrDefault(x => string.Equals(x.Key, p.Key, StringComparison.OrdinalIgnoreCase)) is { Key: not null } match && Contains(match.Value, p.Value)),
        (JsonArray a, JsonArray e) => e.Count == a.Count && e.Select((x, i) => Contains(a[i], x)).All(b => b),
        _ => JsonNode.DeepEquals(actual, expected),
    };

    // ---- validation and flash data ----

    /// <summary>
    /// The request failed validation for these fields: errors flashed to the session (forms), or a 422 JSON response
    /// with <c>errors</c> (JSON requests).
    /// </summary>
    public TestResponse AssertInvalid(params string[] fields)
    {
        var errors = Errors();
        if (errors.Count == 0) return Fail("Expected validation errors, but there are none.");
        var missing = fields.Where(f => !errors.ContainsKey(f)).ToList();
        return missing.Count == 0 ? this : Fail($"Expected validation errors for [{string.Join(", ", missing)}]; the errors are for [{string.Join(", ", errors.Keys)}].");
    }

    public TestResponse AssertValid(params string[] fields)
    {
        var errors = Errors();
        var failing = fields.Length == 0 ? errors.Keys.ToList() : fields.Where(errors.ContainsKey).ToList();
        return failing.Count == 0 ? this : Fail($"Expected no validation errors, but [{string.Join(", ", failing)}] failed: {string.Join(" ", failing.SelectMany(f => errors[f]))}");
    }

    public TestResponse AssertSessionHasErrors(params string[] fields) => AssertInvalid(fields);
    public TestResponse AssertSessionHasNoErrors() => AssertValid();
    public TestResponse AssertJsonValidationErrors(params string[] fields) => AssertUnprocessable().AssertInvalid(fields);

    /// <summary>The validation messages, by field (case-insensitive).</summary>
    public Dictionary<string, string[]> Errors()
    {
        var errors = new Dictionary<string, string[]>(StringComparer.OrdinalIgnoreCase);
        if (Session.TryGetValue(Flash.ErrorsKey, out var flashed) && flashed is string json)
            foreach (var (key, value) in JsonSerializer.Deserialize<Dictionary<string, string[]>>(json)!) errors[key] = value;
        if (Status == 422 && Body.TrimStart().StartsWith('{') && Json()?["errors"] is JsonObject body)
            foreach (var (key, value) in body) errors[key] = value?.AsArray().Select(v => v!.ToString()).ToArray() ?? [];
        return errors;
    }

    /// <summary>A value was flashed with <c>.With(key, value)</c> (optionally equal to <paramref name="value"/>).</summary>
    public TestResponse AssertSessionHas(string key, object? value = null)
    {
        if (!Session.TryGetValue(key, out var actual)) return Fail($"Expected the session to have [{key}]; it has [{string.Join(", ", Session.Keys.Where(k => !k.StartsWith('_')))}].");
        if (value is not null && !Equals(actual?.ToString(), value.ToString())) return Fail($"Expected the session value [{key}] to be [{value}] but it is [{actual}].");
        return this;
    }

    public TestResponse AssertSessionMissing(string key) => Session.ContainsKey(key) ? Fail($"Did not expect [{key}] in the session.") : this;

    /// <summary>Old input flashed for the next request (<c>.WithInput()</c>).</summary>
    public TestResponse AssertOldInput(string field, string? value = null)
    {
        var old = Session.TryGetValue(Flash.OldKey, out var json) && json is string s
            ? JsonSerializer.Deserialize<Dictionary<string, string>>(s)!.ToDictionary(kv => kv.Key, kv => kv.Value, StringComparer.OrdinalIgnoreCase)
            : [];
        if (!old.TryGetValue(field, out var actual)) return Fail($"Expected old input for [{field}].");
        if (value is not null && actual != value) return Fail($"Expected old input [{field}] to be [{value}] but it is [{actual}].");
        return this;
    }

    IDictionary<string, object?> LoadFlash()
    {
        var cookies = SetCookies();
        if (cookies.Count == 0) return new Dictionary<string, object?>();
        using var scope = services.CreateScope();
        var context = new DefaultHttpContext { RequestServices = scope.ServiceProvider };
        context.Request.Headers.Cookie = string.Join("; ", cookies.Where(c => c.Value.Length > 0).Select(c => $"{c.Key}={c.Value}"));
        var provider = scope.ServiceProvider.GetRequiredService<ITempDataProvider>();
        return provider.LoadTempData(context).ToDictionary(kv => kv.Key, kv => (object?)kv.Value);
    }

    // ---- helpers ----

    /// <summary>Print the response (status, headers, body) to the console, then continue.</summary>
    public TestResponse Dump()
    {
        Console.WriteLine($"{Status} {Response.ReasonPhrase}\n{Response.Headers}{Body}");
        return this;
    }

    string Excerpt() => Body.Length > 2000 ? Body[..2000] + "..." : Body;

    TestResponse Fail(string message) => throw new AssertionFailedException(message);
}
