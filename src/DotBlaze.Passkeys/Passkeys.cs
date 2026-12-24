using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Fido2NetLib;
using Fido2NetLib.Objects;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Passkeys;

/// <summary>A user model that can log in with passkeys.</summary>
public interface IPasskeyUser : IAuthenticatable
{
    /// <summary>What the browser shows to tell accounts apart, usually the email address.</summary>
    string GetPasskeyName() => GetType().GetProperty("Email")?.GetValue(this) as string
        ?? throw new InvalidOperationException($"{GetType().Name} has no Email property: implement GetPasskeyName().");

    string GetPasskeyDisplayName() => GetType().GetProperty("Name")?.GetValue(this) as string ?? GetPasskeyName();
}

/// <summary>A registered passkey: the public half of a key pair whose private half stays on the user's device.</summary>
public sealed class Passkey : Model<Passkey>
{
    public long Id { get; set; }
    [Hidden] public string Guard { get; set; } = "";
    [Hidden] public string UserId { get; set; } = "";
    public string Name { get; set; } = "";
    /// <summary>The random id by which the device knows the user (WebAuthn's user handle).</summary>
    [Hidden] public string UserHandle { get; set; } = "";
    /// <summary>SHA-256 of the credential id, which can be too long for an index.</summary>
    [Hidden] public string CredentialHash { get; set; } = "";
    [Hidden] public string CredentialId { get; set; } = "";
    [Hidden] public string PublicKey { get; set; } = "";
    [Hidden] public long SignCount { get; set; }
    [Hidden] public string? Transports { get; set; }
    public DateTime? LastUsedAt { get; set; }
    public DateTime? CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }

    internal static string Hash(byte[] credentialId) => Convert.ToHexStringLower(SHA256.HashData(credentialId));

    internal PublicKeyCredentialDescriptor Descriptor() => new(PublicKeyCredentialType.PublicKey, Convert.FromBase64String(CredentialId),
        string.IsNullOrEmpty(Transports) ? null : JsonSerializer.Deserialize<AuthenticatorTransport[]>(Transports));
}

[Migration("2026_12_24_000002_create_passkeys_table")]
public sealed class CreatePasskeysTable : Migration
{
    public override void Up() => Schema.Create("passkeys", t =>
    {
        t.Id();
        t.String("guard", 100);
        t.String("user_id", 100);
        t.String("name");
        t.String("user_handle", 100);
        t.String("credential_hash", 64).Unique();
        t.Text("credential_id");
        t.Text("public_key");
        t.BigInteger("sign_count");
        t.Text("transports").Nullable();
        t.Timestamp("last_used_at").Nullable();
        t.Timestamps();
        t.Index("guard", "user_id");
    });

    public override void Down() => Schema.DropIfExists("passkeys");
}

/// <summary>The browser's answer was not accepted: a wrong or expired challenge, an unknown passkey, or a bad signature.</summary>
public sealed class PasskeyException(string message, Exception? inner = null) : Exception(message, inner);

/// <summary>
/// Passkeys: log in with Face ID, Touch ID, Windows Hello or a security key instead of a password. <see cref="Routes"/> adds the
/// endpoints for the <c>/_dotblaze/passkeys.js</c> client; the methods here are the same steps for your own controllers.
/// Every method uses the current guard.
/// </summary>
public static class Passkeys
{
    internal static ILogger Log => Facade.Resolve<ILoggerFactory>().CreateLogger("DotBlaze.Passkeys");
    static AuthManager Manager => Facade.Resolve<AuthManager>();
    static IConfiguration Settings => Facade.Resolve<IConfiguration>();

    static IPasskeyUser CurrentUser => Auth.User<IAuthenticatable>() switch
    {
        IPasskeyUser user => user,
        null => throw new InvalidOperationException("Log in first."),
        var other => throw new InvalidOperationException($"{other.GetType().Name} must implement IPasskeyUser to use passkeys."),
    };

    /// <summary>
    /// Register the endpoints, normally in routes/auth.cs: <c>passkeys/login</c>, <c>passkeys/confirm</c> and <c>user/passkeys</c>.
    /// For another guard, put them in a group with its own prefix and names:
    /// <c>Route.Prefix("/staff").Name("staff.").Group(() => Passkeys.Routes("staff"))</c>.
    /// </summary>
    public static void Routes(string? guard = null)
    {
        var suffix = guard is null ? "" : ":" + guard;
        Route.Middleware("guest" + suffix, "throttle:passkeys").Group(() =>
        {
            Route.Get<PasskeyController>("/passkeys/login/options", c => c.LoginOptions).Name("passkeys.login.options");
            Route.Post<PasskeyController>("/passkeys/login", c => c.Login).Name("passkeys.login");
        });
        Route.Middleware("auth" + suffix, "throttle:passkeys").Group(() =>
        {
            Route.Get<PasskeyController>("/passkeys/confirm/options", c => c.ConfirmOptions).Name("passkeys.confirm.options");
            Route.Post<PasskeyController>("/passkeys/confirm", c => c.Confirm).Name("passkeys.confirm");
        });
        string[] manage = Settings.GetValue("passkeys:confirm_password", true) ? ["auth" + suffix, "password.confirm", "throttle:passkeys"] : ["auth" + suffix, "throttle:passkeys"];
        Route.Middleware(manage).Group(() =>
        {
            Route.Get<PasskeyController>("/user/passkeys/options", c => c.RegisterOptions).Name("passkeys.register.options");
            Route.Post<PasskeyController>("/user/passkeys", c => c.Register).Name("passkeys.register");
            Route.Delete<PasskeyController>("/user/passkeys/{id:long}", c => c.Destroy).Name("passkeys.destroy");
        });
    }

    /// <summary>The user's passkeys, oldest first.</summary>
    public static Task<DotBlaze.Support.Collection<Passkey>> For(IAuthenticatable user)
    {
        var (guard, id) = (Guard(user), Key(user));
        return Passkey.Where(p => p.Guard == guard && p.UserId == id).OrderBy(p => p.Id).Get();
    }

    /// <summary>Delete one of the user's passkeys; false if it is not theirs.</summary>
    public static async Task<bool> Delete(IAuthenticatable user, long id)
    {
        if ((await For(user)).FirstOrDefault(p => p.Id == id) is not { } passkey) return false;
        await passkey.Delete();
        return true;
    }

    /// <summary>Delete all of the user's passkeys, for example with their account.</summary>
    public static async Task DeleteAll(IAuthenticatable user)
    {
        foreach (var passkey in await For(user)) await passkey.Delete();
    }

    /// <summary>The options (JSON) for <c>navigator.credentials.create()</c>, to add a passkey for the logged-in user.</summary>
    public static async Task<string> RegistrationOptions()
    {
        var user = CurrentUser;
        var existing = await For(user);
        var options = Library().RequestNewCredential(new RequestNewCredentialParams
        {
            User = new Fido2User
            {
                // The same for all of a user's passkeys, so that a device replaces its old one instead of listing the account twice.
                Id = existing.Count > 0 ? Convert.FromBase64String(existing[0].UserHandle) : RandomNumberGenerator.GetBytes(32),
                Name = user.GetPasskeyName(),
                DisplayName = user.GetPasskeyDisplayName(),
            },
            ExcludeCredentials = [.. existing.Select(p => p.Descriptor())],
            // Discoverable (login needs no email address) and verified (a fingerprint, face or PIN: two factors in one).
            AuthenticatorSelection = new AuthenticatorSelection { ResidentKey = ResidentKeyRequirement.Required, UserVerification = UserVerificationRequirement.Required },
            AttestationPreference = AttestationConveyancePreference.None,
        });
        return await Remember("register", options.ToJson());
    }

    /// <summary>Save the passkey the browser made. Throws <see cref="PasskeyException"/> if its answer is not valid.</summary>
    public static async Task<Passkey> Register(string name, JsonElement credential)
    {
        var user = CurrentUser;
        var options = CredentialCreateOptions.FromJson(await Recall("register"));
        var response = Parse<AuthenticatorAttestationRawResponse>(credential);
        var result = await Verify(() => Library().MakeNewCredentialAsync(new MakeNewCredentialParams
        {
            AttestationResponse = response,
            OriginalOptions = options,
            IsCredentialIdUniqueToUserCallback = async (args, _) =>
            {
                var hash = Passkey.Hash(args.CredentialId);
                return !await Passkey.Where(p => p.CredentialHash == hash).Exists();
            },
        }));

        var passkey = new Passkey
        {
            Guard = Guard(user),
            UserId = Key(user),
            Name = name,
            UserHandle = Convert.ToBase64String(options.User.Id),
            CredentialHash = Passkey.Hash(result.Id),
            CredentialId = Convert.ToBase64String(result.Id),
            PublicKey = Convert.ToBase64String(result.PublicKey),
            SignCount = result.SignCount,
            Transports = result.Transports is { Length: > 0 } transports ? JsonSerializer.Serialize(transports) : null,
        };
        await passkey.Save();
        return passkey;
    }

    /// <summary>The options (JSON) for <c>navigator.credentials.get()</c>, to log in. They name no user.</summary>
    public static Task<string> LoginOptions() => Remember("login", Library().GetAssertionOptions(new GetAssertionOptionsParams
    {
        AllowedCredentials = [],
        UserVerification = UserVerificationRequirement.Required,
    }).ToJson());

    /// <summary>
    /// The user whose passkey signed the challenge, without logging them in. Throws <see cref="PasskeyException"/> if the answer
    /// is not valid.
    /// </summary>
    public static async Task<IAuthenticatable> Validate(JsonElement credential)
    {
        var passkey = await Assert("login", credential, Manager.GuardName, null);
        return await Manager.FindUserById(passkey.UserId) ?? throw new PasskeyException("The passkey's user does not exist.");
    }

    /// <summary>The options (JSON) for <c>navigator.credentials.get()</c>, to confirm that the logged-in user is present.</summary>
    public static async Task<string> ConfirmationOptions() => await Remember("confirm", Library().GetAssertionOptions(new GetAssertionOptionsParams
    {
        AllowedCredentials = [.. (await For(CurrentUser)).Select(p => p.Descriptor())],
        UserVerification = UserVerificationRequirement.Required,
    }).ToJson());

    /// <summary>
    /// Confirm the password with a passkey of the logged-in user, for the <c>password.confirm</c> middleware. Throws
    /// <see cref="PasskeyException"/> if the answer is not valid.
    /// </summary>
    public static async Task Confirm(JsonElement credential)
    {
        var user = CurrentUser;
        await Assert("confirm", credential, Guard(user), Key(user));
        await Auth.PasswordConfirmed();
    }

    static async Task<Passkey> Assert(string purpose, JsonElement credential, string guard, string? userId)
    {
        var options = AssertionOptions.FromJson(await Recall(purpose));
        var response = Parse<AuthenticatorAssertionRawResponse>(credential);
        if (response.RawId is null || response.Response is null) throw new PasskeyException("The answer is incomplete.");

        var hash = Passkey.Hash(response.RawId);
        var passkey = await Passkey.Where(p => p.CredentialHash == hash && p.Guard == guard).First() ?? throw new PasskeyException("Unknown passkey.");
        if (userId is not null && passkey.UserId != userId) throw new PasskeyException("The passkey belongs to another user.");
        // Without allowed credentials the device must say who the user is.
        if (userId is null && response.Response.UserHandle is not { Length: > 0 }) throw new PasskeyException("The answer has no user handle.");

        var result = await Verify(() => Library().MakeAssertionAsync(new MakeAssertionParams
        {
            AssertionResponse = response,
            OriginalOptions = options,
            StoredPublicKey = Convert.FromBase64String(passkey.PublicKey),
            StoredSignatureCounter = (uint)passkey.SignCount,
            IsUserHandleOwnerOfCredentialIdCallback = (args, _) => Task.FromResult(
                CryptographicOperations.FixedTimeEquals(args.UserHandle, Convert.FromBase64String(passkey.UserHandle))),
        }));
        passkey.SignCount = result.SignCount;
        passkey.LastUsedAt = Date.UtcNow.UtcDateTime;
        await passkey.Save();
        return passkey;
    }

    static async Task<T> Verify<T>(Func<Task<T>> verify)
    {
        try { return await verify(); }
        catch (Fido2VerificationException e) { throw new PasskeyException(e.Message, e); }
    }

    static T Parse<T>(JsonElement credential) where T : class
    {
        try { return credential.ValueKind == JsonValueKind.Object ? credential.Deserialize<T>()! : throw new PasskeyException("The credential is missing."); }
        catch (Exception e) when (e is JsonException or FormatException) { throw new PasskeyException("The credential is malformed.", e); }
    }

    static int Timeout => Settings.GetValue("passkeys:timeout", 60000);

    sealed record Challenge(string Options, long ExpiresAt, string Id);

    static string SessionKey(string purpose) => Manager.Key("passkeys." + purpose);

    static async Task<string> Remember(string purpose, string options)
    {
        await Session.Put(SessionKey(purpose), new Challenge(options, Date.UtcNow.AddMilliseconds(Timeout).ToUnixTimeSeconds(), Guid.NewGuid().ToString("N")));
        return options;
    }

    /// <summary>A challenge is valid once, and only for the session and the purpose it was made for.</summary>
    static async Task<string> Recall(string purpose)
    {
        if (await Session.Pull<Challenge>(SessionKey(purpose)) is not { } challenge || challenge.ExpiresAt < Date.UtcNow.ToUnixTimeSeconds())
            throw new PasskeyException("The challenge is missing or has expired.");
        // With the cookie session driver an old session can be sent again, so the server keeps the used ones too.
        if (!await Cache.Add("passkeys:used:" + challenge.Id, true, TimeSpan.FromMilliseconds(Timeout) + TimeSpan.FromMinutes(1)))
            throw new PasskeyException("The challenge was already used.");
        return challenge.Options;
    }

    static string Key(IAuthenticatable user) => user.GetAuthIdentifier().ToString()!;

    /// <summary>The guard a user's passkeys belong to: the current one if it logs in this model, otherwise the first that does.</summary>
    static string Guard(IAuthenticatable user)
    {
        var options = Facade.Resolve<AuthOptions>();
        return Manager.Guard.UserType.IsInstanceOfType(user) ? Manager.GuardName
            : options.Guards.FirstOrDefault(g => g.UserType.IsInstanceOfType(user))?.Name
            ?? throw new InvalidOperationException($"No guard logs in {user.GetType().Name} models.");
    }

    static Fido2 Library()
    {
        var url = Uri.TryCreate(Settings["app:url"], UriKind.Absolute, out var parsed) ? parsed : null;
        var id = Settings["passkeys:relying_party_id"] is { Length: > 0 } configured ? configured : url?.Host;
        var origins = Settings.GetSection("passkeys:allowed_origins").GetChildren().Select(o => o.Value!.TrimEnd('/')).ToHashSet();
        if (origins.Count == 0 && url is not null) origins.Add(url.GetLeftPart(UriPartial.Authority));
        if (id is null || origins.Count == 0)
            throw new InvalidOperationException("Set APP_URL, or passkeys.relying_party_id and passkeys.allowed_origins in config/Passkeys.cs, to use passkeys.");
        return new(new Fido2Configuration { ServerDomain = id, ServerName = Settings["app:name"] ?? id, Origins = origins, Timeout = (uint)Timeout });
    }
}

public sealed class PasskeysServiceProvider : Provider
{
    internal static readonly byte[] Script = Read();
    static readonly string Version = '"' + Convert.ToHexStringLower(SHA256.HashData(Script))[..16] + '"';

    public override void Register(IServiceCollection services, IConfiguration config) =>
        Publishes(services, new Dictionary<string, string> { ["publish/Passkeys.cs.stub"] = "config/Passkeys.cs" }, "config", "passkeys-config");

    public override void Boot(WebApplication app)
    {
        if (RateLimiter.Limiter("passkeys") is null)
            RateLimiter.For("passkeys", context => Limit.PerMinute(20).By(Auth.Id()?.ToString() ?? context.Connection.RemoteIpAddress?.ToString()));
        app.MapGet("/_dotblaze/passkeys.js", (HttpContext context) =>
        {
            context.Response.Headers.CacheControl = "no-cache";
            return Results.Bytes(Script, "text/javascript; charset=utf-8", entityTag: new(Version));
        });
    }

    static byte[] Read()
    {
        using var stream = typeof(PasskeysServiceProvider).Assembly.GetManifestResourceStream("DotBlaze.Passkeys.passkeys.js")!;
        using var buffer = new MemoryStream();
        stream.CopyTo(buffer);
        return buffer.ToArray();
    }
}
