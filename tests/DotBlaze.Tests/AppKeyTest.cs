using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class AppKeyTest
{
    static readonly string Key = AppKey.Generate();

    [Fact]
    public async Task Apps_with_the_same_app_key_read_each_others_data_without_storing_keys()
    {
        var first = await TestApp.Create(new() { ["app:key"] = Key });
        var second = await TestApp.Create(new() { ["app:key"] = Key });
        var other = await TestApp.Create(new() { ["app:key"] = AppKey.Generate() });

        var secret = await first.Run(() => Task.FromResult(Crypt.Encrypt("hello")));
        Assert.Equal("hello", await second.Run(() => Task.FromResult(Crypt.Decrypt<string>(secret))));
        await other.Run(() =>
        {
            Assert.Throws<DecryptException>(() => Crypt.Decrypt<string>(secret));
            return Task.CompletedTask;
        });

        var root = first.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().ContentRootPath;
        Assert.False(Directory.Exists(Path.Combine(root, "storage", "framework", "keys")));
    }

    [Fact]
    public async Task Previous_keys_still_decrypt_and_the_current_key_encrypts()
    {
        string old = AppKey.Generate(), older = AppKey.Generate();
        var before = await TestApp.Create(new() { ["app:key"] = old });
        var secret = await before.Run(() => Task.FromResult(Crypt.Encrypt("hello")));

        // Several random keys: which one encrypts must not depend on their order or IDs.
        for (var i = 0; i < 5; i++)
        {
            var current = AppKey.Generate();
            var rotated = await TestApp.Create(new() { ["app:key"] = current, ["app:previous_keys"] = $"{older}, {old},{current}" });
            Assert.Equal("hello", await rotated.Run(() => Task.FromResult(Crypt.Decrypt<string>(secret))));
            var fresh = await rotated.Run(() => Task.FromResult(Crypt.Encrypt("new")));
            var after = await TestApp.Create(new() { ["app:key"] = current });
            Assert.Equal("new", await after.Run(() => Task.FromResult(Crypt.Decrypt<string>(fresh))));
        }

        var list = await TestApp.Create(new() { ["app:key"] = AppKey.Generate(), ["app:previous_keys:0"] = old });
        Assert.Equal("hello", await list.Run(() => Task.FromResult(Crypt.Decrypt<string>(secret))));

        var invalid = await TestApp.Create(new() { ["app:key"] = AppKey.Generate(), ["app:previous_keys"] = "short" });
        await invalid.Run(() =>
        {
            Assert.Contains("APP_PREVIOUS_KEYS", Assert.ThrowsAny<Exception>(() => Crypt.Encrypt(1)).ToString());
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task A_plain_key_of_32_characters_works_and_a_short_one_fails_with_a_clear_message()
    {
        var plain = await TestApp.Create(new() { ["app:key"] = new string('k', 32) });
        await plain.Run(() => { Assert.Equal(1, Crypt.Decrypt<int>(Crypt.Encrypt(1))); return Task.CompletedTask; });

        var invalid = await TestApp.Create(new() { ["app:key"] = "too-short" });
        await invalid.Run(() =>
        {
            var error = Assert.ThrowsAny<Exception>(() => Crypt.Encrypt(1));
            Assert.Contains("key:generate", error.ToString());
            return Task.CompletedTask;
        });
    }

    [Fact]
    public async Task Key_generate_writes_app_key_to_env_and_does_not_replace_it_without_force()
    {
        var app = await TestApp.Create();
        var root = app.Services.GetRequiredService<Microsoft.Extensions.Hosting.IHostEnvironment>().ContentRootPath;
        await File.WriteAllLinesAsync(Path.Combine(root, ".env.example"), ["# comment", "APP_KEY=", "APP_URL=http://localhost"]);

        var output = new StringWriter();
        var error = new StringWriter();
        Assert.Equal(0, await Commands.Call(app.Services, ["key:generate"], output, error, default));
        var env = await File.ReadAllLinesAsync(Path.Combine(root, ".env"));
        Assert.Matches("^APP_KEY=base64:[A-Za-z0-9+/=]{44}$", env[1]);
        Assert.Equal(32, AppKey.Parse(env[1]["APP_KEY=".Length..]).Length);
        Assert.Equal("APP_URL=http://localhost", env[2]);

        Assert.Equal(1, await Commands.Call(app.Services, ["key:generate"], output, error, default));
        Assert.Contains("already set", error.ToString());
        Assert.Equal(env, await File.ReadAllLinesAsync(Path.Combine(root, ".env")));

        Assert.Equal(0, await Commands.Call(app.Services, ["key:generate", "--force"], output, error, default));
        Assert.NotEqual(env[1], (await File.ReadAllLinesAsync(Path.Combine(root, ".env")))[1]);

        var shown = new StringWriter();
        Assert.Equal(0, await Commands.Call(app.Services, ["key:generate", "--show"], shown, error, default));
        Assert.StartsWith("base64:", shown.ToString().Trim());
    }
}
