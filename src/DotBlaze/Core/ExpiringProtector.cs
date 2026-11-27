using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.WebUtilities;

namespace DotBlaze;

/// <summary>ASP.NET Core time-limited tokens checked against the application clock.</summary>
internal sealed class ExpiringProtector(IDataProtectionProvider provider, string purpose)
{
    readonly IDataProtector protector = provider.CreateProtector(purpose);
    static readonly UTF8Encoding Utf8 = new(false, true);

    public string Protect(string value, TimeSpan lifetime) =>
        protector.ToTimeLimitedDataProtector().Protect(value, Date.UtcNow.Add(lifetime));

    public string Unprotect(string token)
    {
        try
        {
            // Keep the platform's v1 envelope: old tokens and older app instances remain compatible.
            var data = protector.CreateProtector("Microsoft.AspNetCore.DataProtection.TimeLimitedDataProtector.v1")
                .Unprotect(WebEncoders.Base64UrlDecode(token));
            if (data.Length < sizeof(long)) throw new CryptographicException("Invalid expiring token.");
            var ticks = checked((long)BinaryPrimitives.ReadUInt64BigEndian(data));
            var expiration = new DateTimeOffset(ticks, TimeSpan.Zero);
            if (Date.UtcNow > expiration) throw new CryptographicException("The token has expired.");
            return Utf8.GetString(data, sizeof(long), data.Length - sizeof(long));
        }
        catch (Exception e) when (e is FormatException or ArgumentException or OverflowException)
        {
            throw new CryptographicException("Invalid expiring token.", e);
        }
    }
}
