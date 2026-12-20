using System.Net;
using System.Text.Json.Nodes;
using AngleSharp.Html.Parser;
using DotBlaze;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

public sealed partial class OperationsTest
{
    // The matching realm is disposable and published on a random loopback port only.
    sealed class Keycloak(IConfigurationSection config, string issuer) : SocialiteProvider(config)
    {
        protected override string AuthorizeUrl => issuer + "/auth";
        protected override string TokenUrl => issuer + "/token";
        protected override IEnumerable<string> DefaultScopes => ["openid", "profile", "email"];

        protected override async Task<SocialiteUser> UserFromToken(string token, JsonNode tokenResponse)
        {
            var profile = (await Http.WithToken(token).AcceptJson().Get(issuer + "/userinfo")).Throw().Json()!;
            return new SocialiteUser
            {
                Id = profile["sub"]!.ToString(),
                Email = profile["email"]!.ToString(),
                Token = token
            };
        }
    }

    [LiveProviderFact("DBZ_TEST_KEYCLOAK", "DBZ_KEYCLOAK_PORT")]
    public Task External_oauth_code_flow_with_keycloak() => app.Run(async () =>
    {
        var port = int.Parse(Environment.GetEnvironmentVariable("DBZ_KEYCLOAK_PORT")!);
        var origin = $"http://127.0.0.1:{port}";
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["test:client_id"] = "dotblaze-test",
            ["test:client_secret"] = "local-fixture-only",
            ["test:redirect"] = "http://127.0.0.1/callback"
        }).Build();
        var provider = new Keycloak(config.GetSection("test"), origin + "/realms/dotblaze/protocol/openid-connect");
        var services = ServiceScope.Current;
        var accessor = services.GetRequiredService<IHttpContextAccessor>();
        var previous = accessor.HttpContext;
        var context = new DefaultHttpContext { RequestServices = services };
        accessor.HttpContext = context;
        try
        {
            using var browser = new HttpClient(new HttpClientHandler { AllowAutoRedirect = false, UseCookies = false });
            using var challenge = await browser.GetAsync(await provider.RedirectUrlAsync());
            var html = await challenge.EnsureSuccessStatusCode().Content.ReadAsStringAsync();
            using var page = await new HtmlParser().ParseDocumentAsync(html);
            var action = new Uri(page.QuerySelector("#kc-form-login")!.GetAttribute("action")!);
            Assert.Equal(origin, action.GetLeftPart(UriPartial.Authority));
            // Keycloak marks loopback cookies Secure. HttpClient lacks the browser localhost exception.
            // Replay this fixture's cookies only to the exact same loopback origin, without redirects.
            browser.DefaultRequestHeaders.Add("Cookie", string.Join("; ",
                challenge.Headers.GetValues("Set-Cookie").Select(value => value.Split(';')[0])));
            using var login = await browser.PostAsync(action, new FormUrlEncodedContent(new Dictionary<string, string>
            {
                ["username"] = "editor", ["password"] = "local-test-password"
            }));
            Assert.Equal(HttpStatusCode.Found, login.StatusCode);
            var callback = login.Headers.Location!;
            Assert.Equal(config["test:redirect"], callback.GetLeftPart(UriPartial.Path));
            context.Request.QueryString = new QueryString(callback.Query);
            var user = await provider.User();
            Assert.Equal("editor@example.test", user.Email);
            Assert.False(string.IsNullOrWhiteSpace(user.Id));
            Assert.False(string.IsNullOrWhiteSpace(user.Token));
            await Assert.ThrowsAsync<InvalidStateException>(() => provider.User());
        }
        finally { accessor.HttpContext = previous; }
    });
}
