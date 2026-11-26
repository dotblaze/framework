using Microsoft.Extensions.DependencyInjection;
using System.Globalization;

namespace DotBlaze.Tests;

[Collection("database")]
public class LangTest
{
    static async Task<TestApp> AppWithLang()
    {
        var dir = Directory.CreateTempSubdirectory("dotblaze-lang-").FullName;
        File.WriteAllText(Path.Combine(dir, "id.json"), """{ "Welcome back!": "Selamat datang kembali!", "Hello :name": "Halo :name" }""");
        Directory.CreateDirectory(Path.Combine(dir, "id"));
        File.WriteAllText(Path.Combine(dir, "id", "messages.json"), """
            {
              // comments are allowed
              "welcome": "Selamat datang, :Name",
              "apples": "{0} Tidak ada apel|{1} Satu apel|[2,*] :count apel",
              "nested": { "deep": "Dalam" },
            }
            """);
        Directory.CreateDirectory(Path.Combine(dir, "en"));
        File.WriteAllText(Path.Combine(dir, "en", "messages.json"), """{ "only_english": "Only in English", "apples": "apple|apples", "shout": "Hi :NAME" }""");
        return await TestApp.Create(new() { ["app:lang_path"] = dir, ["app:locale"] = "en", ["app:fallback_locale"] = "en" });
    }

    [Fact]
    public async Task Translates_with_placeholders_plurals_and_fallback()
    {
        var app = await AppWithLang();
        await app.Run(() =>
        {
            Assert.Equal("en", Lang.Locale);
            Assert.Equal("Welcome back!", Lang.Get("Welcome back!"));         // no en.json: the key itself
            Assert.Equal("Hi ALI", Lang.Get("messages.shout", new { name = "ali" }));
            Assert.Equal("apples", Lang.Choice("messages.apples", 3));
            Assert.Equal("apple", Lang.Choice("messages.apples", 1));

            Lang.SetLocale("id");
            Assert.True(Lang.IsLocale("id"));
            Assert.Equal("id", CultureInfo.CurrentUICulture.Name);
            Assert.Equal("Selamat datang kembali!", Support.Functions.__("Welcome back!"));
            Assert.Equal("Halo Ali", Lang.Get("Hello :name", new { name = "Ali" }));
            Assert.Equal("Selamat datang, Ali", Lang.Get("messages.welcome", new { name = "ali" }));
            Assert.Equal("Dalam", Lang.Get("messages.nested.deep"));
            Assert.Equal("Tidak ada apel", Lang.Choice("messages.apples", 0));
            Assert.Equal("Satu apel", Lang.Choice("messages.apples", 1));
            Assert.Equal("12 apel", Support.Functions.TransChoice("messages.apples", 12));
            Assert.Equal("Only in English", Lang.Get("messages.only_english"));   // fallback locale
            Assert.False(Lang.Has("messages.only_english"));
            Assert.True(Lang.Has("messages.welcome"));
            Assert.Equal("missing.key", Lang.Get("missing.key"));
            Assert.Equal("Halo Ali", Lang.Get("Hello :name", new { name = "Ali" }, locale: "id"));
            return Task.CompletedTask;
        });
    }
}

public class LocaleJob : Job, IShouldQueue
{
    public required string Key { get; init; }
    public override Task Handle()
    {
        Probe.Record(Key, Lang.Locale);
        return Task.CompletedTask;
    }
}

[Collection("database")]
public class QueuedLocaleTest
{
    [Fact]
    public async Task Jobs_run_in_the_locale_they_were_dispatched_in()
    {
        var app = await TestApp.Create(new() { ["app:locale"] = "en" });
        var key = Guid.NewGuid().ToString("N");
        await app.Run(async () =>
        {
            Lang.SetLocale("id");
            await new LocaleJob { Key = key }.Dispatch();
        });
        var worker = app.Services.GetRequiredService<Worker>();
        while (await worker.RunNext("default")) { }
        Assert.Equal(["id"], Probe.Of(key));
    }
}

public class TotpTest
{
    // RFC 6238 appendix B (SHA-1), last six digits.
    [Theory]
    [InlineData(59, "287082")]
    [InlineData(1111111109, "081804")]
    [InlineData(1111111111, "050471")]
    [InlineData(1234567890, "005924")]
    [InlineData(2000000000, "279037")]
    public void Matches_the_rfc_test_vectors(long unixTime, string code)
    {
        var secret = Totp.Base32(System.Text.Encoding.ASCII.GetBytes("12345678901234567890"));
        Assert.Equal("GEZDGNBVGY3TQOJQGEZDGNBVGY3TQOJQ", secret);
        var time = DateTimeOffset.FromUnixTimeSeconds(unixTime);
        Assert.Equal(code, Totp.Code(secret, time));
        Assert.Equal(unixTime / 30, Totp.Matches(secret, code, time));
        Assert.Equal(unixTime / 30, Totp.Matches(secret, code, time.AddSeconds(30)));   // one step of drift
        Assert.Null(Totp.Matches(secret, code, time.AddSeconds(90)));
        Assert.Null(Totp.Matches(secret, "12345", time));
        Assert.Equal(System.Text.Encoding.ASCII.GetBytes("12345678901234567890"), Totp.FromBase32(secret));
    }
}
