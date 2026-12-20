# OAuth authorization and consent

Run a complete authorization-code exchange with PKCE, consent, access-token validation and revocation through OpenIddict.

[DotBlaze.Passport](../src/DotBlaze.Passport) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Passport
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.Passport/DotBlaze.Passport.csproj
```

Use the test project's SQLite, TestHost, OpenIddict and Duende.IdentityModel references. This standalone fixture runs both an in-process server and a loopback TLS listener. It creates a temporary database and ephemeral keys. In a deployed host configure persistent credentials and apply reviewed EF migrations instead of calling `EnsureCreatedAsync`.

<a name="usage"></a>

## Integration steps

1. Configure the EF context with `UseOpenIddict` and register `AddPassport`. Register the exact callback and permitted scopes for each client. Keep the token and resource endpoints on their intended authentication schemes.
2. Map the consent endpoint with antiforgery checks. Replace the fixed test user and approval callback with session identity and current application policy. Preserve client state and the PKCE verifier across the redirect.
3. Exchange the code once, send the resulting bearer token and enforce both scope and resource permissions. Revoke access and verify a second exchange cannot reuse the code. The test-only certificate callback is tied to a temporary loopback certificate.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PassportGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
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

public sealed class PassportGuideTest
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
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PassportGuideTest
```

Both transports reject an ungranted scope and check the callback and state. The resource returns 200 with the access token and 401 after revocation. Reusing the code yields invalid_grant. No third-party OAuth account is used.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Passport`. The linked declarations include implementation details and any additional members.

<a name="api-consent"></a>

### [`Consent`](../src/DotBlaze.Passport/Consent.cs)

```text
Task Handle(HttpContext context, IAntiforgery csrf, Func<Task<string?>> subject, Func<string, string, IEnumerable<string>, Task<bool>> authorized)
```

<a name="api-passportserver"></a>

### [`PassportServer`](../src/DotBlaze.Passport/Passport.cs)

```text
IServiceCollection AddPassport<T>(this IServiceCollection services, Action<OpenIddictServerBuilder> credentials, params string[] scopes)
Task RegisterPublicClient(IOpenIddictApplicationManager manager, string id, Uri redirect, params string[] scopes)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Invalid grant.** Check the original redirect URI, client ID and verifier. Start a fresh flow when the code has expired or been used.
- **Resource returns 401.** Inspect the validation scheme, token state and requested scopes. Never print the token, verifier or client secrets to diagnostics.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Protocol.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Passport_code
```

[Api tokens](api-tokens.md) · [Authentication](authentication.md) · [Authorization](authorization.md)
