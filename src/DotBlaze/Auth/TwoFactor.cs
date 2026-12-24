using System.Security.Cryptography;
using System.Text;
using System.Text.Json;

namespace DotBlaze;

/// <summary>
/// A user model with two-factor authentication (like Laravel Fortify's TwoFactorAuthenticatable). The properties map to
/// the <c>two_factor_secret</c>, <c>two_factor_recovery_codes</c>, and <c>two_factor_confirmed_at</c> columns; the secret
/// and the codes are stored encrypted. Mark them <c>[Hidden]</c>.
/// </summary>
public interface ITwoFactorAuthenticatable : IAuthenticatable
{
    string? TwoFactorSecret { get; set; }
    string? TwoFactorRecoveryCodes { get; set; }
    DateTime? TwoFactorConfirmedAt { get; set; }
}

/// <summary>
/// Time-based one-time passwords (authenticator apps) and recovery codes, and the login challenge.
/// <code>
/// await TwoFactor.Enable(user);                 // then show TwoFactor.QrCodeUrl(user) / TwoFactor.Secret(user)
/// await TwoFactor.Confirm(user, "123456");      // the first code from the app turns it on
/// </code>
/// </summary>
public static class TwoFactor
{
    const string PendingUser = "login.id", PendingRemember = "login.remember", PendingGuard = "login.guard";

    /// <summary>Is two-factor authentication on (enabled and confirmed)?</summary>
    public static bool Enabled(ITwoFactorAuthenticatable user) => user.TwoFactorSecret is not null && user.TwoFactorConfirmedAt is not null;

    /// <summary>Is a secret waiting for its first code (<see cref="Confirm"/>)?</summary>
    public static bool Pending(ITwoFactorAuthenticatable user) => user.TwoFactorSecret is not null && user.TwoFactorConfirmedAt is null;

    /// <summary>Create a new secret and recovery codes; two-factor authentication is on once <see cref="Confirm"/> succeeds.</summary>
    public static Task Enable(ITwoFactorAuthenticatable user)
    {
        user.TwoFactorSecret = Crypt.Encrypt(Totp.GenerateSecret());
        user.TwoFactorRecoveryCodes = Crypt.Encrypt(NewRecoveryCodes());
        user.TwoFactorConfirmedAt = null;
        return Save(user);
    }

    /// <summary>Turn it on with a code from the authenticator app. False if the code is wrong.</summary>
    public static async Task<bool> Confirm(ITwoFactorAuthenticatable user, string code)
    {
        if (user.TwoFactorSecret is null || !await VerifyCode(user, code)) return false;
        user.TwoFactorConfirmedAt = Date.UtcNow.UtcDateTime;
        await Save(user);
        return true;
    }

    public static Task Disable(ITwoFactorAuthenticatable user)
    {
        user.TwoFactorSecret = null;
        user.TwoFactorRecoveryCodes = null;
        user.TwoFactorConfirmedAt = null;
        return Save(user);
    }

    /// <summary>The secret (Base32), for typing into an authenticator app.</summary>
    public static string Secret(ITwoFactorAuthenticatable user) =>
        Crypt.Decrypt<string>(user.TwoFactorSecret ?? throw new InvalidOperationException("Two-factor authentication is not enabled."))!;

    /// <summary>The <c>otpauth://</c> URL to show as a QR code (issuer: <c>app.name</c>).</summary>
    public static string QrCodeUrl(ITwoFactorAuthenticatable user, string? issuer = null)
    {
        issuer ??= Config.Get<string>("app.name") ?? "DotBlaze";
        var account = user.GetType().GetProperty("Email")?.GetValue(user)?.ToString() ?? user.GetAuthIdentifier().ToString();
        var label = Uri.EscapeDataString($"{issuer}:{account}");
        return $"otpauth://totp/{label}?secret={Secret(user)}&issuer={Uri.EscapeDataString(issuer)}&algorithm=SHA1&digits=6&period=30";
    }

    public static IReadOnlyList<string> RecoveryCodes(ITwoFactorAuthenticatable user) =>
        user.TwoFactorRecoveryCodes is null ? [] : Crypt.Decrypt<List<string>>(user.TwoFactorRecoveryCodes)!;

    public static Task RegenerateRecoveryCodes(ITwoFactorAuthenticatable user)
    {
        user.TwoFactorRecoveryCodes = Crypt.Encrypt(NewRecoveryCodes());
        return Save(user);
    }

    /// <summary>
    /// Check a code from the authenticator app (the current 30-second step, or one either side for clock drift). A code
    /// is accepted only once.
    /// </summary>
    public static async Task<bool> VerifyCode(ITwoFactorAuthenticatable user, string code)
    {
        if (user.TwoFactorSecret is null) return false;
        var step = Totp.Matches(Secret(user), code.Replace(" ", ""), Date.UtcNow);
        if (step is null) return false;
        // Replay protection: the same code (step) cannot be used twice within its validity.
        return await Cache.Add($"2fa-used:{user.GetType().Name}:{user.GetAuthIdentifier()}:{step}", true, TimeSpan.FromMinutes(2));
    }

    /// <summary>Use a recovery code: true if it was valid; it is then replaced by a new one.</summary>
    public static async Task<bool> UseRecoveryCode(ITwoFactorAuthenticatable user, string code)
    {
        if (user is not IModel model || user.TwoFactorRecoveryCodes is null) return false;
        var used = false;
        await Cache.Lock($"2fa-recovery:{user.GetType().FullName}:{user.GetAuthIdentifier()}", TimeSpan.FromSeconds(15)).Block(TimeSpan.FromSeconds(5), async () =>
        {
            await model.Reload();
            used = await ReplaceRecoveryCode(user, code);
        });
        return used;
    }

    static async Task<bool> ReplaceRecoveryCode(ITwoFactorAuthenticatable user, string code)
    {
        var codes = RecoveryCodes(user).ToList();
        var index = codes.FindIndex(c => CryptographicOperations.FixedTimeEquals(Encoding.UTF8.GetBytes(c), Encoding.UTF8.GetBytes(code.Trim())));
        if (index < 0) return false;
        codes[index] = RecoveryCode();
        user.TwoFactorRecoveryCodes = Crypt.Encrypt(codes);
        await Save(user);
        return true;
    }

    // ---- login challenge ----

    /// <summary>
    /// The password was right but the user has two-factor authentication: remember them in the session instead of logging
    /// them in, and send them to the challenge page.
    /// </summary>
    public static async Task Challenge(ITwoFactorAuthenticatable user, bool remember = false)
    {
        await Session.Regenerate();
        await Session.Put(PendingUser, user.GetAuthIdentifier().ToString());
        await Session.Put(PendingRemember, remember);
        // The same id can be another user with another guard.
        await Session.Put(PendingGuard, Facade.Resolve<AuthManager>().GuardName);
    }

    /// <summary>The user waiting for the challenge, or null.</summary>
    public static async Task<ITwoFactorAuthenticatable?> ChallengedUser()
    {
        if (await Session.Get<string>(PendingUser) is not { } id) return null;
        return await (await ChallengedGuard()).FindUserById(id) as ITwoFactorAuthenticatable;
    }

    static async Task<AuthManager> ChallengedGuard()
    {
        var auth = Facade.Resolve<AuthManager>();
        return await Session.Get<string>(PendingGuard) is { } guard ? auth.For(guard) : auth;
    }

    /// <summary>Answer the challenge with an app code or a recovery code; logs the user in when it is right.</summary>
    public static async Task<bool> CompleteChallenge(string? code, string? recoveryCode)
    {
        if (await ChallengedUser() is not { } user) return false;
        var valid = !string.IsNullOrWhiteSpace(code) ? await VerifyCode(user, code)
            : !string.IsNullOrWhiteSpace(recoveryCode) && await UseRecoveryCode(user, recoveryCode);
        if (!valid) return false;
        var remember = await Session.Get<bool>(PendingRemember);
        var guard = await ChallengedGuard();
        await Session.Forget(PendingUser, PendingRemember, PendingGuard);
        await guard.Login(user, remember);
        return true;
    }

    static List<string> NewRecoveryCodes() => Enumerable.Range(0, 8).Select(_ => RecoveryCode()).ToList();
    static string RecoveryCode() => $"{Str.Random(10).ToLowerInvariant()}-{Str.Random(10).ToLowerInvariant()}";

    static Task Save(ITwoFactorAuthenticatable user) =>
        user is IModel model ? model.SaveQuietly() : throw new InvalidOperationException($"{user.GetType().Name} is not a model.");
}

/// <summary>RFC 6238 time-based one-time passwords (HMAC-SHA1, 6 digits, 30 seconds), as authenticator apps use.</summary>
public static class Totp
{
    const string Alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567";

    /// <summary>A new random secret, Base32 encoded (160 bits).</summary>
    public static string GenerateSecret() => Base32(RandomNumberGenerator.GetBytes(20));

    /// <summary>The code for a time.</summary>
    public static string Code(string secret, DateTimeOffset time) => Code(FromBase32(secret), time.ToUnixTimeSeconds() / 30);

    /// <summary>The time step the code matches (now, or one step either side), or null.</summary>
    public static long? Matches(string secret, string code, DateTimeOffset time, int window = 1)
    {
        if (code.Length != 6 || !code.All(char.IsAsciiDigit)) return null;
        var key = FromBase32(secret);
        var step = time.ToUnixTimeSeconds() / 30;
        for (var offset = -window; offset <= window; offset++)
            if (CryptographicOperations.FixedTimeEquals(Encoding.ASCII.GetBytes(Code(key, step + offset)), Encoding.ASCII.GetBytes(code)))
                return step + offset;
        return null;
    }

    static string Code(byte[] key, long step)
    {
        var counter = BitConverter.GetBytes(step);
        if (BitConverter.IsLittleEndian) Array.Reverse(counter);
        var hash = HMACSHA1.HashData(key, counter);
        var offset = hash[^1] & 0x0f;
        var binary = ((hash[offset] & 0x7f) << 24) | (hash[offset + 1] << 16) | (hash[offset + 2] << 8) | hash[offset + 3];
        return (binary % 1_000_000).ToString("D6");
    }

    public static string Base32(byte[] data)
    {
        var sb = new StringBuilder();
        for (int i = 0, bits = 0, value = 0; i < data.Length; i++)
        {
            value = (value << 8) | data[i];
            bits += 8;
            while (bits >= 5) { sb.Append(Alphabet[(value >> (bits - 5)) & 31]); bits -= 5; }
            if (i == data.Length - 1 && bits > 0) sb.Append(Alphabet[(value << (5 - bits)) & 31]);
        }
        return sb.ToString();
    }

    public static byte[] FromBase32(string text)
    {
        var bytes = new List<byte>();
        int bits = 0, value = 0;
        foreach (var c in text.TrimEnd('=').ToUpperInvariant())
        {
            var index = Alphabet.IndexOf(c);
            if (index < 0) throw new FormatException($"'{c}' is not a Base32 character.");
            value = (value << 5) | index;
            bits += 5;
            if (bits >= 8) { bytes.Add((byte)((value >> (bits - 8)) & 0xff)); bits -= 8; }
        }
        return [.. bytes];
    }
}
