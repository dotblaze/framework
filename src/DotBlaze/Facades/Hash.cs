using System.Security.Cryptography;
using System.Text;

namespace DotBlaze;

/// <summary>Password hashing (PBKDF2-SHA256). Iteration count: config <c>hashing.iterations</c>.</summary>
public static class Hash
{
    static Hasher Hasher => Facade.Resolve<Hasher>();

    public static string Make(string password) => Hasher.Make(password);
    public static bool Check(string password, string? hashed) => Hasher.Check(password, hashed);
    public static bool NeedsRehash(string hashed) => Hasher.NeedsRehash(hashed);
    /// <summary>True if the value is already a DotBlaze hash (used by the Hashed cast to avoid double hashing).</summary>
    public static bool IsHashed(string value) => Hasher.IsHashed(value);
}

public sealed class Hasher(IConfiguration config)
{
    const string Prefix = "$pbkdf2-sha256$";
    const int SaltSize = 16, KeySize = 32;
    // OWASP (2023) recommendation for PBKDF2-HMAC-SHA256.
    const int DefaultIterations = 600_000;

    int Iterations => config.GetValue("hashing:iterations", DefaultIterations);

    public string Make(string password)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var key = Derive(password, salt, Iterations);
        return $"{Prefix}{Iterations}${Convert.ToBase64String(salt)}${Convert.ToBase64String(key)}";
    }

    public bool Check(string password, string? hashed)
    {
        if (!TryParse(hashed, out var iterations, out var salt, out var expected)) return false;
        return CryptographicOperations.FixedTimeEquals(Derive(password, salt, iterations), expected);
    }

    public bool NeedsRehash(string hashed) => !TryParse(hashed, out var iterations, out _, out _) || iterations != Iterations;

    public bool IsHashed(string value) => TryParse(value, out _, out _, out _);

    static byte[] Derive(string password, byte[] salt, int iterations) =>
        Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes(password), salt, iterations, HashAlgorithmName.SHA256, KeySize);

    static bool TryParse(string? hashed, out int iterations, out byte[] salt, out byte[] key)
    {
        iterations = 0; salt = key = [];
        if (hashed is null || !hashed.StartsWith(Prefix, StringComparison.Ordinal)) return false;

        var parts = hashed[Prefix.Length..].Split('$');
        if (parts.Length != 3 || !int.TryParse(parts[0], out iterations) || iterations <= 0) return false;

        try
        {
            salt = Convert.FromBase64String(parts[1]);
            key = Convert.FromBase64String(parts[2]);
        }
        catch (FormatException) { return false; }

        return salt.Length == SaltSize && key.Length == KeySize;
    }
}
