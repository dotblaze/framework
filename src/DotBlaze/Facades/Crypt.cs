using System.Security.Cryptography;
using System.Text.Json;
using Microsoft.AspNetCore.DataProtection;

namespace DotBlaze;

/// <summary>Authenticated encryption on top of ASP.NET Core Data Protection.</summary>
public static class Crypt
{
    const string Purpose = "DotBlaze.Crypt";

    static IDataProtector Protector => Facade.Resolve<IDataProtectionProvider>().CreateProtector(Purpose);

    public static string Encrypt<T>(T value) => Protector.Protect(JsonSerializer.Serialize(value));

    /// <exception cref="DecryptException">Payload is corrupt, tampered with, or encrypted with another key.</exception>
    public static T Decrypt<T>(string payload)
    {
        try
        {
            return JsonSerializer.Deserialize<T>(Protector.Unprotect(payload))!;
        }
        catch (Exception e) when (e is CryptographicException or FormatException or JsonException)
        {
            throw new DecryptException("Payload is invalid or has been tampered with.", e);
        }
    }
}

public sealed class DecryptException(string message, Exception inner) : Exception(message, inner);
