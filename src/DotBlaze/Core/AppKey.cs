using System.Security.Cryptography;
using System.Xml.Linq;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption;
using Microsoft.AspNetCore.DataProtection.AuthenticatedEncryption.ConfigurationModel;
using Microsoft.AspNetCore.DataProtection.KeyManagement;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace DotBlaze;

/// <summary>
/// The application key (<c>APP_KEY</c>, <c>app.key</c>), like Laravel's. When set, it is the only source of the Data Protection
/// keys (Crypt, the login cookie, CSRF tokens, sessions, signed URLs, live components): every server and worker with the same
/// key can read each other's data, and nothing is written to storage.
/// </summary>
internal static class AppKey
{
    public const string Prefix = "base64:";

    /// <summary>A new random key in the <c>base64:...</c> format (32 bytes).</summary>
    public static string Generate() => Prefix + Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));

    /// <summary>The key's bytes: <c>base64:</c> followed by at least 32 bytes, or a plain string of at least 32 characters.</summary>
    public static byte[] Parse(string key)
    {
        byte[] bytes;
        if (key.StartsWith(Prefix, StringComparison.Ordinal))
        {
            try { bytes = Convert.FromBase64String(key[Prefix.Length..]); }
            catch (FormatException) { throw Invalid(); }
        }
        else bytes = System.Text.Encoding.UTF8.GetBytes(key);
        if (bytes.Length < 32) throw Invalid();
        return bytes;
    }

    /// <summary><c>app.previous_keys</c>: a comma-separated string (<c>APP_PREVIOUS_KEYS</c>) or an array.</summary>
    static IEnumerable<string> Previous(IConfiguration config)
    {
        var section = config.GetSection("app:previous_keys");
        var values = section.Value is { } text ? text.Split(',') : section.GetChildren().Select(c => c.Value ?? "");
        return values.Select(v => v.Trim()).Where(v => v.Length > 0);
    }

    static InvalidOperationException Invalid() => new(
        "The application key (APP_KEY), and every key in APP_PREVIOUS_KEYS, must be \"base64:\" followed by 32 random bytes, or at least 32 characters. Run `dotblaze key:generate`.");

    /// <summary>Use <c>app.key</c> for Data Protection, if it is set. Returns false when there is no key.</summary>
    public static bool Configure(IServiceCollection services, IConfiguration config)
    {
        if (config["app:key"] is not { Length: > 0 } current) return false;
        IKeyManager manager;
        try
        {
            var key = AppKeyEntry.From(Parse(current));
            // The newest active key encrypts, so previous keys are older. All of them decrypt.
            var previous = Previous(config).Select(k => AppKeyEntry.From(Parse(k), previous: true)).Where(k => k.KeyId != key.KeyId).DistinctBy(k => k.KeyId);
            manager = new AppKeyManager([key, .. previous]);
        }
        // The app still starts (so `key:generate --force` can fix it); encrypting or decrypting anything fails with this message.
        catch (InvalidOperationException invalid) { manager = new InvalidAppKey(invalid.Message); }
        services.Replace(ServiceDescriptor.Singleton<IKeyManager>(manager));
        services.Configure<KeyManagementOptions>(o => o.AutoGenerateKeys = false);
        return true;
    }
}

/// <summary>A Data Protection key derived from an application key: the same key always gives the same key id and secret.</summary>
internal sealed class AppKeyEntry : IKey
{
    static readonly DateTimeOffset Start = new(2000, 1, 1, 0, 0, 0, TimeSpan.Zero);
    readonly Lazy<IAuthenticatedEncryptor?> encryptor;

    AppKeyEntry(Guid id, byte[] secret, DateTimeOffset start)
    {
        KeyId = id;
        CreationDate = ActivationDate = start;
        ExpirationDate = DateTimeOffset.MaxValue.AddYears(-1);
        Descriptor = new AuthenticatedEncryptorDescriptor(new AuthenticatedEncryptorConfiguration(), new Secret(secret));
        encryptor = new(() => new AuthenticatedEncryptorFactory(NullLoggerFactory.Instance).CreateEncryptorInstance(this));
    }

    public static AppKeyEntry From(byte[] key, bool previous = false)
    {
        var id = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 16, info: "DotBlaze.DataProtection.KeyId"u8.ToArray());
        var secret = HKDF.DeriveKey(HashAlgorithmName.SHA256, key, 64, info: "DotBlaze.DataProtection.MasterKey"u8.ToArray());
        return new AppKeyEntry(new Guid(id), secret, previous ? Start.AddYears(-1) : Start);
    }

    public DateTimeOffset ActivationDate { get; }
    public DateTimeOffset CreationDate { get; }
    public DateTimeOffset ExpirationDate { get; }
    public bool IsRevoked => false;
    public Guid KeyId { get; }
    public IAuthenticatedEncryptorDescriptor Descriptor { get; }
    public IAuthenticatedEncryptor? CreateEncryptor() => encryptor.Value;
}

/// <summary>Serves the key derived from <c>app.key</c>; never creates, stores, or revokes keys.</summary>
internal sealed class AppKeyManager(IReadOnlyCollection<IKey> keys) : IKeyManager
{
    public IReadOnlyCollection<IKey> GetAllKeys() => keys;
    public IKey CreateNewKey(DateTimeOffset activationDate, DateTimeOffset expirationDate) => keys.First();
    public CancellationToken GetCacheExpirationToken() => CancellationToken.None;
    public void RevokeKey(Guid keyId, string? reason = null) =>
        throw new NotSupportedException("Keys derived from APP_KEY cannot be revoked: generate a new APP_KEY instead.");
    public void RevokeAllKeys(DateTimeOffset revocationDate, string? reason = null) =>
        throw new NotSupportedException("Keys derived from APP_KEY cannot be revoked: generate a new APP_KEY instead.");
}

internal sealed class InvalidAppKey(string message) : IKeyManager
{
    public IReadOnlyCollection<IKey> GetAllKeys() => throw new InvalidOperationException(message);
    public IKey CreateNewKey(DateTimeOffset activationDate, DateTimeOffset expirationDate) => throw new InvalidOperationException(message);
    public CancellationToken GetCacheExpirationToken() => CancellationToken.None;
    public void RevokeKey(Guid keyId, string? reason = null) => throw new InvalidOperationException(message);
    public void RevokeAllKeys(DateTimeOffset revocationDate, string? reason = null) => throw new InvalidOperationException(message);
}
