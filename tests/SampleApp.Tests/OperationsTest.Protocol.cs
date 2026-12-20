using System.Net;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using DotBlaze.Passport;
using Duende.IdentityModel.Client;
using Microsoft.AspNetCore;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.TestHost;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using OpenIddict.Server.AspNetCore;
using OpenIddict.Validation.AspNetCore;

namespace SampleApp.Tests;

public sealed partial class OperationsTest
{
    public sealed class OAuthDb(DbContextOptions<OAuthDb> options) : DbContext(options);

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Passport_code_exchange_requires_consent_registered_redirect_and_pkce(bool network)
    {
        await using var db = new SqliteConnection("Data Source=:memory:");
        await db.OpenAsync();
        var builder = WebApplication.CreateBuilder();
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=localhost", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        var names = new SubjectAlternativeNameBuilder();
        names.AddDnsName("localhost");
        names.AddIpAddress(IPAddress.Loopback);
        request.CertificateExtensions.Add(names.Build());
        using var ephemeral = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddMinutes(-1), DateTimeOffset.UtcNow.AddHours(1));
        // Schannel requires a certificate with a key container for a Kestrel TLS listener.
        using var certificate = X509CertificateLoader.LoadPkcs12(ephemeral.Export(X509ContentType.Pkcs12), null);
        if (network) builder.WebHost.ConfigureKestrel(k => k.Listen(IPAddress.Loopback, 0, listener => listener.UseHttps(certificate)));
        else builder.WebHost.UseTestServer();
        builder.Services.AddDbContext<OAuthDb>(o => { o.UseSqlite(db); o.UseOpenIddict(); });
        builder.Services.AddAuthentication();
        builder.Services.AddAntiforgery();
        builder.Services.AddPassport<OAuthDb>(o => o.AddEphemeralEncryptionKey().AddEphemeralSigningKey(), "read", "write");
        await using var host = builder.Build();
        host.UseAuthentication();
        host.MapMethods("/oauth/authorize", ["GET", "POST"], (HttpContext context, Microsoft.AspNetCore.Antiforgery.IAntiforgery csrf) =>
            Consent.Handle(context, csrf, () => Task.FromResult<string?>("alice"), (_, _, _) => Task.FromResult(true)));
        host.MapGet("/resource", async (HttpContext context) =>
        {
            var result = await context.AuthenticateAsync(OpenIddictValidationAspNetCoreDefaults.AuthenticationScheme);
            return result.Principal?.HasScope("read") == true ? Results.Ok() : Results.Unauthorized();
        });
        await using (var scope = host.Services.CreateAsyncScope())
        {
            await scope.ServiceProvider.GetRequiredService<OAuthDb>().Database.EnsureCreatedAsync();
            await PassportServer.RegisterPublicClient(scope.ServiceProvider.GetRequiredService<IOpenIddictApplicationManager>(),
                "test", new Uri("https://client.example/callback"), "read");
        }
        await host.StartAsync();
        using var client = network ? new HttpClient(new HttpClientHandler
        {
            AllowAutoRedirect = false, UseCookies = false, UseProxy = false,
            ServerCertificateCustomValidationCallback = (_, cert, _, _) => certificate.Equals(cert)
        }) : host.GetTestClient();
        client.BaseAddress = new Uri(network ? host.Urls.Single() : "https://server.example");
        const string callback = "https://client.example/callback";
        var verifier = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(48));
        var challenge = WebEncoders.Base64UrlEncode(SHA256.HashData(Encoding.ASCII.GetBytes(verifier)));
        var state = WebEncoders.Base64UrlEncode(RandomNumberGenerator.GetBytes(24));
        var authorize = new RequestUrl(new Uri(client.BaseAddress, "/oauth/authorize").AbsoluteUri)
            .CreateAuthorizeUrl("test", "code", scope: "read", redirectUri: callback, state: state,
                codeChallengeMethod: "S256", codeChallenge: challenge);
        Assert.Equal(HttpStatusCode.BadRequest, (await client.GetAsync(authorize.Replace("client.example", "other.example"))).StatusCode);
        var consent = await client.GetAsync(authorize);
        var html = await consent.Content.ReadAsStringAsync();
        Assert.Contains("Allow test?", html);
        var fields = System.Text.RegularExpressions.Regex.Matches(html, "name=\"([^\"]+)\" value=\"([^\"]+)\"")
            .Where(m => m.Groups[1].Value != "decision").ToDictionary(m => m.Groups[1].Value, m => WebUtility.HtmlDecode(m.Groups[2].Value));
        client.DefaultRequestHeaders.Add("Cookie", consent.Headers.GetValues("Set-Cookie").First().Split(';')[0]);
        fields["decision"] = "no";
        Assert.Contains("error=", (await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(fields))).Headers.Location?.Query);
        fields["decision"] = "yes";
        var excessive = await client.GetAsync(authorize.Replace("scope=read", "scope=write"));
        Assert.Equal(HttpStatusCode.BadRequest, excessive.StatusCode);
        Assert.Contains("error", await excessive.Content.ReadAsStringAsync());
        var location = (await client.PostAsync("/oauth/authorize", new FormUrlEncodedContent(fields))).Headers.Location!;
        Assert.Equal(callback, location.GetLeftPart(UriPartial.Path));
        Assert.Equal(state, QueryHelpers.ParseQuery(location.Query)["state"].ToString());
        var code = QueryHelpers.ParseQuery(location.Query)["code"].ToString();
        Assert.NotEmpty(code);
        client.DefaultRequestHeaders.Remove("Cookie");
        Task<TokenResponse> Token() => client.RequestAuthorizationCodeTokenAsync(new AuthorizationCodeTokenRequest
        {
            Address = new Uri(client.BaseAddress, "/oauth/token").AbsoluteUri,
            ClientId = "test", ClientCredentialStyle = ClientCredentialStyle.PostBody,
            Code = code, RedirectUri = callback, CodeVerifier = verifier
        });
        var response = await Token();
        Assert.False(response.IsError, response.ErrorDescription ?? response.Error);
        var token = response.AccessToken;
        Assert.False(string.IsNullOrEmpty(token));
        Task<HttpResponseMessage> Resource() => client.SendAsync(new(HttpMethod.Get, "/resource")
            { Headers = { Authorization = new("Bearer", token) } });
        Assert.Equal(HttpStatusCode.OK, (await Resource()).StatusCode);
        var revoked = await client.RevokeTokenAsync(new TokenRevocationRequest
        {
            Address = new Uri(client.BaseAddress, "/oauth/revoke").AbsoluteUri,
            ClientId = "test", ClientCredentialStyle = ClientCredentialStyle.PostBody, Token = token
        });
        Assert.False(revoked.IsError, revoked.Error);
        Assert.Equal(HttpStatusCode.Unauthorized, (await Resource()).StatusCode);
        Assert.Equal("invalid_grant", (await Token()).Error);
    }
}
