using DotBlaze.Support;
using System.Net.Http.Headers;
using System.Net.Http.Json;

namespace DotBlaze.Testing;

/// <summary>
/// A browser for tests: keeps cookies, does not follow redirects (unless <see cref="FollowingRedirects"/>), and adds a
/// valid CSRF token to every POST, PUT, PATCH, and DELETE. Every request returns a <see cref="TestResponse"/>.
/// </summary>
public sealed class TestClient
{
    readonly IServiceProvider services;
    readonly Func<Func<Task>, Task> run;
    readonly HttpClient http;
    readonly Dictionary<string, string> headers = new(StringComparer.OrdinalIgnoreCase);
    IAuthenticatable? actingAs;
    string? actingGuard;
    bool csrf = true, followRedirects;

    TestClient(HttpClient http, IServiceProvider services, Func<Func<Task>, Task> run)
    {
        this.http = http;
        this.services = services;
        this.run = run;
    }

    internal static TestClient For<TProgram>(TestApp<TProgram> app, HttpClient http) where TProgram : class => new(http, app.Services, app.Run);

    /// <summary>The underlying client, for anything not wrapped here.</summary>
    public HttpClient Http => http;

    /// <summary>Log this browser in as <paramref name="user"/> (a saved model) before the next request, with the default guard or the one named.</summary>
    public TestClient ActingAs(IAuthenticatable user, string? guard = null)
    {
        actingAs = user;
        actingGuard = guard;
        return this;
    }

    public TestClient WithHeader(string name, string value)
    {
        headers[name] = value;
        return this;
    }

    public TestClient WithHeaders(IDictionary<string, string> values)
    {
        foreach (var (name, value) in values) headers[name] = value;
        return this;
    }

    /// <summary>Send <c>Accept: application/json</c> with every request.</summary>
    public TestClient AcceptJson() => WithHeader("Accept", "application/json");

    /// <summary>Send unsafe requests without a CSRF token (to test the 419 response).</summary>
    public TestClient WithoutCsrfToken()
    {
        csrf = false;
        return this;
    }

    /// <summary>Follow redirects (GET), so the response is the final page.</summary>
    public TestClient FollowingRedirects()
    {
        followRedirects = true;
        return this;
    }

    // ---- requests ----

    public Task<TestResponse> Get(string uri) => Send(HttpMethod.Get, uri, null);
    public Task<TestResponse> GetJson(string uri) => Send(HttpMethod.Get, uri, null, json: true);

    /// <summary>POST form fields (an anonymous object or dictionary), like a browser form.</summary>
    public Task<TestResponse> Post(string uri, object? data = null) => Send(HttpMethod.Post, uri, Form(data));
    public Task<TestResponse> Put(string uri, object? data = null) => Send(HttpMethod.Put, uri, Form(data));
    public Task<TestResponse> Patch(string uri, object? data = null) => Send(HttpMethod.Patch, uri, Form(data));
    public Task<TestResponse> Delete(string uri, object? data = null) => Send(HttpMethod.Delete, uri, Form(data));

    /// <summary>JSON body and <c>Accept: application/json</c>, like an API client.</summary>
    public Task<TestResponse> PostJson(string uri, object? data = null) => Send(HttpMethod.Post, uri, JsonContent.Create(data ?? new { }), json: true);
    public Task<TestResponse> PutJson(string uri, object? data = null) => Send(HttpMethod.Put, uri, JsonContent.Create(data ?? new { }), json: true);
    public Task<TestResponse> PatchJson(string uri, object? data = null) => Send(HttpMethod.Patch, uri, JsonContent.Create(data ?? new { }), json: true);
    public Task<TestResponse> DeleteJson(string uri, object? data = null) => Send(HttpMethod.Delete, uri, JsonContent.Create(data ?? new { }), json: true);

    /// <summary>A multipart form with files: <c>.Upload("/avatar", new { Name = "x" }, ("Avatar", "me.png", bytes))</c>.</summary>
    public Task<TestResponse> Upload(string uri, object? data, params (string Field, string FileName, byte[] Content)[] files)
    {
        var form = new MultipartFormDataContent();
        foreach (var (name, value) in Fields(data)) form.Add(new StringContent(value), name);
        foreach (var (field, fileName, content) in files) form.Add(new ByteArrayContent(content), field, fileName);
        return Send(HttpMethod.Post, uri, form);
    }

    /// <summary>The live component named <paramref name="name"/> on <paramref name="page"/>, to drive it like the browser does.</summary>
    public async Task<LiveTester> Live(string page, string name) => await LiveTester.Find(this, page, name);

    internal async Task<TestResponse> Send(HttpMethod method, string uri, HttpContent? content, bool json = false)
    {
        if (actingAs is { } user)
        {
            actingAs = null;
            var login = await http.GetAsync($"{TestingEndpoints.Login}?type={Uri.EscapeDataString(user.GetType().AssemblyQualifiedName!)}&id={Uri.EscapeDataString(user.GetAuthIdentifier().ToString()!)}&guard={actingGuard}");
            if (!login.IsSuccessStatusCode) throw new InvalidOperationException("ActingAs failed: " + await login.Content.ReadAsStringAsync());
        }

        var request = new HttpRequestMessage(method, uri) { Content = content };
        foreach (var (name, value) in headers) request.Headers.TryAddWithoutValidation(name, value);
        if (json) request.Headers.Accept.Add(new MediaTypeWithQualityHeaderValue("application/json"));
        if (csrf && method != HttpMethod.Get && method != HttpMethod.Head)
            request.Headers.Add("RequestVerificationToken", await http.GetStringAsync(TestingEndpoints.Csrf));

        var response = await http.SendAsync(request);
        for (var hops = 0; followRedirects && hops < 10 && (int)response.StatusCode is >= 300 and < 400 && response.Headers.Location is { } location; hops++)
            response = await http.GetAsync(location);
        return await TestResponse.Read(response, services, run);
    }

    static FormUrlEncodedContent Form(object? data) => new(Fields(data));

    static IEnumerable<KeyValuePair<string, string>> Fields(object? data) =>
        data is null ? [] : Naming.ToDictionary(data).Select(kv => KeyValuePair.Create(kv.Key, kv.Value switch
        {
            null => "",
            bool b => b ? "true" : "false",
            IFormattable f => f.ToString(null, System.Globalization.CultureInfo.InvariantCulture),
            var v => v.ToString() ?? "",
        }));
}
