using System.ComponentModel.DataAnnotations.Schema;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// A user model that can issue API tokens (Laravel Sanctum's HasApiTokens). Requests with
/// <c>Authorization: Bearer {token}</c> are then authenticated as that user, so the <c>auth</c> middleware and
/// <c>Auth.User()</c> work for API clients too.
/// </summary>
public interface IHasApiTokens : IAuthenticatable;

/// <summary>A row of the <c>personal_access_tokens</c> table. Only a SHA-256 hash of the token is stored.</summary>
[Table("personal_access_tokens")]
public sealed class PersonalAccessToken : Model<PersonalAccessToken>
{
    public long Id { get; set; }
    public string TokenableType { get; set; } = "";
    public string TokenableId { get; set; } = "";
    public string Name { get; set; } = "";
    [Hidden] public string Token { get; set; } = "";
    /// <summary>JSON array of abilities; <c>["*"]</c> allows everything.</summary>
    public string? Abilities { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? ExpiresAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    [Appends] public string[] AbilityList => JsonSerializer.Deserialize<string[]>(Abilities ?? "[\"*\"]") ?? [];

    /// <summary>Does the token have this ability (or <c>*</c>)?</summary>
    public bool Can(string ability) => AbilityList.Contains("*") || AbilityList.Contains(ability);
    public bool Cant(string ability) => !Can(ability);

    internal static string Hash(string plain) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(plain))).ToLowerInvariant();

    /// <summary>The token row for a plain-text token (<c>"{id}|{secret}"</c> or just the secret), or null.</summary>
    public static async Task<PersonalAccessToken?> FindToken(string plain)
    {
        if (plain.Split('|', 2) is [var id, var secret] && long.TryParse(id, out var key))
        {
            var token = await Query().AsNoTracking().Find(key);
            return token is not null && CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(token.Token), Encoding.ASCII.GetBytes(Hash(secret))) ? token : null;
        }
        var hash = Hash(plain);
        return await Where(t => t.Token == hash).AsNoTracking().First();
    }
}

/// <summary>A token just created: <see cref="PlainTextToken"/> is shown once; only its hash is stored.</summary>
public sealed record NewAccessToken(PersonalAccessToken AccessToken, string PlainTextToken);

public static class ApiTokenExtensions
{
    /// <summary>
    /// Issue a token: <c>(await user.CreateToken("cli", ["posts:create"])).PlainTextToken</c>. Abilities default to <c>*</c>
    /// (everything); <paramref name="expiresAt"/> overrides <c>auth.tokens.expiration</c>.
    /// </summary>
    public static async Task<NewAccessToken> CreateToken(this IHasApiTokens user, string name, string[]? abilities = null, DateTime? expiresAt = null)
    {
        var (type, id) = Notifiables.Morph(user);
        var secret = Str.Random(40);
        var token = new PersonalAccessToken
        {
            TokenableType = type,
            TokenableId = id,
            Name = name,
            Token = PersonalAccessToken.Hash(secret),
            Abilities = JsonSerializer.Serialize(abilities ?? ["*"]),
            ExpiresAt = expiresAt,
        };
        await token.Save();
        return new NewAccessToken(token, $"{token.Id}|{secret}");
    }

    /// <summary>The user's tokens.</summary>
    public static Query<PersonalAccessToken> Tokens(this IHasApiTokens user)
    {
        var (type, id) = Notifiables.Morph(user);
        return PersonalAccessToken.Where(t => t.TokenableType == type && t.TokenableId == id);
    }

    /// <summary>The token the current request was authenticated with (null for a login cookie).</summary>
    public static PersonalAccessToken? CurrentAccessToken(this IHasApiTokens user) => ApiTokens.Current;

    /// <summary>
    /// May the current request do this? True with a token that has the ability, and always for a user logged in with the
    /// cookie (like Sanctum's transient token).
    /// </summary>
    public static bool TokenCan(this IHasApiTokens user, string ability) => ApiTokens.Current?.Can(ability) ?? true;
}

internal static class ApiTokens
{
    internal const string ItemKey = "dotblaze.auth.token";

    public static PersonalAccessToken? Current =>
        ServiceScope.TryCurrent?.GetService<IHttpContextAccessor>()?.HttpContext?.Items[ItemKey] as PersonalAccessToken;

    /// <summary>The bearer token's user, or null (unknown, expired, or not a token of the user model).</summary>
    public static async Task<IAuthenticatable?> Authenticate(HttpContext context, AuthOptions options, Func<object, Task<IAuthenticatable?>> findUser)
    {
        var header = context.Request.Headers.Authorization.ToString();
        if (!header.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase)) return null;
        if (!typeof(IHasApiTokens).IsAssignableFrom(options.UserType)) return null;

        var token = await PersonalAccessToken.FindToken(header["Bearer ".Length..].Trim());
        if (token is null || token.TokenableType != options.UserType.Name) return null;
        var now = Date.UtcNow.UtcDateTime;
        var configured = context.RequestServices.GetRequiredService<IConfiguration>().GetValue<int?>("auth:tokens:expiration");
        if (token.ExpiresAt is { } expires && expires <= now) return null;
        if (configured is { } minutes && token.CreatedAt is { } created && created.AddMinutes(minutes) <= now) return null;

        var user = await findUser(token.TokenableId);
        if (user is null) return null;
        context.Items[ItemKey] = token;
        // At most one write a minute per token.
        if (token.LastUsedAt is null || token.LastUsedAt < now.AddMinutes(-1))
            await DB.Table("personal_access_tokens").Where("id", token.Id).Update(new { last_used_at = now });
        return user;
    }
}

/// <summary>
/// Middleware "abilities": the request's token must have every listed ability (<c>abilities:posts:create,posts:delete</c>).
/// Middleware "ability" (with <see cref="Any"/>): at least one. Users logged in with the cookie always pass.
/// </summary>
public class CheckAbilities : IParameterizedRouteMiddleware
{
    protected virtual bool Any => false;

    public async Task Handle(HttpContext context, Func<Task> next, string[] parameters)
    {
        if (!Auth.Check())
        {
            context.Response.StatusCode = StatusCodes.Status401Unauthorized;
            await context.Response.WriteAsJsonAsync(new { message = "Unauthenticated." });
            return;
        }
        var token = ApiTokens.Current;
        var allowed = token is null || (Any ? parameters.Any(token.Can) : parameters.All(token.Can));
        if (!allowed)
        {
            context.Response.StatusCode = StatusCodes.Status403Forbidden;
            await context.Response.WriteAsJsonAsync(new { message = "Invalid ability provided." });
            return;
        }
        await next();
    }
}

public sealed class CheckForAnyAbility : CheckAbilities
{
    protected override bool Any => true;
}

internal sealed class PruneExpiredTokensCommand : Command
{
    public override string Signature => "tokens:prune-expired {--hours=24 : Only tokens that expired more than this many hours ago}";
    public override string Description => "Delete expired API tokens";

    public override async Task<int> Handle()
    {
        var cutoff = Date.UtcNow.UtcDateTime.AddHours(-double.Parse(Option("hours") ?? "24", System.Globalization.CultureInfo.InvariantCulture));
        var deleted = await PersonalAccessToken.Where(t => t.ExpiresAt != null && t.ExpiresAt < cutoff).ForceDelete();
        Info($"{deleted} expired token(s) deleted.");
        return 0;
    }
}
