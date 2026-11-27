using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;

namespace DotBlaze.Tests;

public class SocialiteTest
{
    static SocialiteProvider Microsoft(string? tenant = null)
    {
        Facade.Swap<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["services:microsoft:client_id"] = "client",
            ["services:microsoft:client_secret"] = "secret",
            ["services:microsoft:redirect"] = "https://example.test/auth/microsoft/callback",
            ["services:microsoft:tenant"] = tenant,
        }).Build());
        var context = new DefaultHttpContext();
        context.Request.QueryString = new QueryString("?code=abc");
        Facade.Swap<IHttpContextAccessor>(new HttpContextAccessor { HttpContext = context });
        return Socialite.Driver("microsoft").Stateless();
    }

    [Theory]
    [InlineData(null, "common")]
    [InlineData("", "common")]
    [InlineData("consumers", "consumers")]
    [InlineData("organizations", "organizations")]
    [InlineData("contoso.onmicrosoft.com", "contoso.onmicrosoft.com")]
    public async Task Microsoft_uses_the_tenant_for_authorization_and_token_exchange(string? tenant, string expected)
    {
        var provider = Microsoft(tenant);
        var http = Http.Fake(new()
        {
            [$"login.microsoftonline.com/{expected}/oauth2/v2.0/token"] = Http.Response(new { access_token = "ms_token" }),
            ["graph.microsoft.com/v1.0/me"] = Http.Response(new { id = "user-id" }),
        });

        var url = new Uri(await provider.RedirectUrlAsync());
        Assert.Equal($"https://login.microsoftonline.com/{expected}/oauth2/v2.0/authorize", url.GetLeftPart(UriPartial.Path));
        var query = QueryHelpers.ParseQuery(url.Query);
        Assert.Equal("client", query["client_id"].ToString());
        Assert.Equal("https://example.test/auth/microsoft/callback", query["redirect_uri"].ToString());
        Assert.Equal("code", query["response_type"].ToString());
        Assert.Equal("User.Read", query["scope"].ToString());
        Assert.False(query.ContainsKey("state"));

        await provider.User();
        var token = Assert.Single(http.Sent, r => r.Method == "POST");
        Assert.Equal($"https://login.microsoftonline.com/{expected}/oauth2/v2.0/token", token.Url);
        var form = QueryHelpers.ParseQuery(token.Body);
        Assert.Equal("client", form["client_id"].ToString());
        Assert.Equal("secret", form["client_secret"].ToString());
        Assert.Equal("abc", form["code"].ToString());
        Assert.Equal("authorization_code", form["grant_type"].ToString());
        Assert.Equal("https://example.test/auth/microsoft/callback", form["redirect_uri"].ToString());
    }

    [Theory]
    [InlineData("mail@example.com", "principal@example.com", "mail@example.com")]
    [InlineData(null, "principal@example.com", "principal@example.com")]
    [InlineData("", "principal@example.com", "principal@example.com")]
    [InlineData(null, null, null)]
    [InlineData(" ", "", null)]
    public async Task Microsoft_maps_the_graph_profile_and_token_details(string? mail, string? principal, string? email)
    {
        var provider = Microsoft();
        var http = Http.Fake(new()
        {
            ["login.microsoftonline.com/common/oauth2/v2.0/token"] = Http.Response(new { access_token = "ms_token", refresh_token = "refresh", expires_in = 3600 }),
            ["graph.microsoft.com/v1.0/me"] = Http.Response(new { id = "user-id", displayName = "Microsoft User", mail, userPrincipalName = principal }),
        });

        var user = await provider.User();

        Assert.Equal("user-id", user.Id);
        Assert.Equal("Microsoft User", user.Name);
        Assert.Equal(principal, user.Nickname);
        Assert.Equal(email, user.Email);
        Assert.Equal("ms_token", user.Token);
        Assert.Equal("refresh", user.RefreshToken);
        Assert.Equal(3600, user.ExpiresIn);
        Assert.Null(user.Avatar);
        Assert.Equal("user-id", user.Raw!["id"]!.GetValue<string>());
        http.AssertSent(r => r.Url == "https://graph.microsoft.com/v1.0/me" && r.Headers["Authorization"] == "Bearer ms_token");
        http.AssertSentCount(2);
    }

    [Fact]
    public async Task Microsoft_propagates_graph_errors()
    {
        var provider = Microsoft();
        Http.Fake(new()
        {
            ["login.microsoftonline.com/common/oauth2/v2.0/token"] = Http.Response(new { access_token = "ms_token" }),
            ["graph.microsoft.com/v1.0/me"] = Http.Response(new { error = new { code = "InvalidAuthenticationToken" } }, 401),
        });

        var error = await Assert.ThrowsAsync<HttpRequestException>(() => provider.User());

        Assert.Equal(System.Net.HttpStatusCode.Unauthorized, error.StatusCode);
    }
}
