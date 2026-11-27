using System.Security.Cryptography;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.WebUtilities;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.Hosting.Internal;

namespace DotBlaze.Tests;

public class ClockTokenTest
{
    [Fact]
    public void Expiring_tokens_interoperate_with_platform_tokens_and_honor_application_time()
    {
        var provider = new EphemeralDataProtectionProvider();
        var standard = provider.CreateProtector("test").ToTimeLimitedDataProtector();
        var application = new ExpiringProtector(provider, "test");
        using var clock = Date.Freeze(DateTimeOffset.UtcNow);
        var old = standard.Protect("old", TimeSpan.FromHours(1));
        var created = application.Protect("new", TimeSpan.FromHours(1));
        Assert.Equal("old", application.Unprotect(old));
        Assert.Equal("new", standard.Unprotect(created));
        clock.Advance(TimeSpan.FromHours(2));
        Assert.Throws<CryptographicException>(() => application.Unprotect(old));
        Assert.Throws<CryptographicException>(() => application.Unprotect(created));

        using var historical = Date.Freeze(DateTimeOffset.Parse("2000-01-01T00:00:00Z"));
        var historicalToken = application.Protect("historical", TimeSpan.FromMinutes(1));
        Assert.Equal("historical", application.Unprotect(historicalToken));
        historical.Advance(TimeSpan.FromMinutes(2));
        Assert.Throws<CryptographicException>(() => application.Unprotect(historicalToken));
    }

    [Fact]
    public void Expiring_tokens_reject_tampering_invalid_headers_and_other_purposes()
    {
        var provider = new EphemeralDataProtectionProvider();
        var application = new ExpiringProtector(provider, "test");
        var token = application.Protect("secret", TimeSpan.FromHours(1));
        var bytes = WebEncoders.Base64UrlDecode(token);
        bytes[^1] ^= 1;
        Assert.Throws<CryptographicException>(() => application.Unprotect(WebEncoders.Base64UrlEncode(bytes)));
        Assert.Throws<CryptographicException>(() => new ExpiringProtector(provider, "other").Unprotect(token));
        var raw = provider.CreateProtector("test").CreateProtector("Microsoft.AspNetCore.DataProtection.TimeLimitedDataProtector.v1");
        foreach (var invalid in new[] { new byte[2], Enumerable.Repeat((byte)255, 8).ToArray() })
            Assert.Throws<CryptographicException>(() => application.Unprotect(WebEncoders.Base64UrlEncode(raw.Protect(invalid))));
        Assert.Throws<CryptographicException>(() => application.Unprotect("not-a-token"));
    }

    [Fact]
    public async Task Upload_tokens_expire_without_waiting_for_another_upload_to_clean_up()
    {
        var path = Directory.CreateTempSubdirectory("dotblaze-clock-upload-").FullName;
        try
        {
            var uploads = new LiveUploads(new EphemeralDataProtectionProvider(),
                new HostingEnvironment { ContentRootPath = path }, new ConfigurationBuilder().Build());
            using var clock = Date.Freeze(DateTimeOffset.Parse("2000-01-01T00:00:00Z"));
            using var body = new MemoryStream("upload"u8.ToArray());
            var file = await uploads.Save(new FormFile(body, 0, body.Length, "cover", "cover.txt")
            {
                Headers = new HeaderDictionary(),
                ContentType = "text/plain",
            });
            Assert.NotNull(uploads.Find(file.Token));
            clock.Advance(TimeSpan.FromHours(25));
            Assert.Null(uploads.Find(file.Token));
            Assert.True(File.Exists(file.TempPath)); // expiration is checked independently of cleanup
        }
        finally { Directory.Delete(path, recursive: true); }
    }
}
