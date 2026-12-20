using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using OpenIddict.Abstractions;
using static OpenIddict.Abstractions.OpenIddictConstants;

namespace DotBlaze.Passport;

/// <summary>Opt-in OpenIddict authorization code server. The host supplies signing and encryption credentials and the consent endpoint.</summary>
public static class PassportServer
{
    public static IServiceCollection AddPassport<T>(this IServiceCollection services,
        Action<OpenIddictServerBuilder> credentials, params string[] scopes) where T : DbContext
    {
        services.AddOpenIddict()
            .AddCore(options => options.UseEntityFrameworkCore().UseDbContext<T>())
            .AddServer(options =>
            {
                options.SetAuthorizationEndpointUris("/oauth/authorize")
                    .SetTokenEndpointUris("/oauth/token").SetRevocationEndpointUris("/oauth/revoke")
                    .AllowAuthorizationCodeFlow().RequireProofKeyForCodeExchange().RegisterScopes(scopes);
                options.UseAspNetCore().EnableAuthorizationEndpointPassthrough();
                credentials(options);
            })
            .AddValidation(options =>
            {
                options.UseLocalServer();
                options.EnableTokenEntryValidation();
                options.UseAspNetCore();
            });
        return services;
    }

    public static async Task RegisterPublicClient(IOpenIddictApplicationManager manager, string id, Uri redirect, params string[] scopes)
    {
        if (!redirect.IsAbsoluteUri || redirect.Scheme != "https" || redirect.Fragment != "" || redirect.UserInfo != "")
            throw new ArgumentException("Register an exact HTTPS callback.");
        var client = new OpenIddictApplicationDescriptor
        {
            ClientId = id, ClientType = ClientTypes.Public, ConsentType = ConsentTypes.Explicit,
            RedirectUris = { redirect },
            Permissions = { Permissions.Endpoints.Authorization, Permissions.Endpoints.Token, Permissions.Endpoints.Revocation,
                Permissions.GrantTypes.AuthorizationCode, Permissions.ResponseTypes.Code },
            Requirements = { Requirements.Features.ProofKeyForCodeExchange }
        };
        foreach (var scope in scopes) client.Permissions.Add(Permissions.Prefixes.Scope + scope);
        await manager.CreateAsync(client);
    }
}
