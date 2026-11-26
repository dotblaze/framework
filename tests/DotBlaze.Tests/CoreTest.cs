using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace DotBlaze.Tests;

public class CoreTest
{
    static IServiceProvider Services(Dictionary<string, string?>? config = null)
    {
        var services = new ServiceCollection();
        services.AddSingleton<IConfiguration>(new ConfigurationBuilder()
            .AddInMemoryCollection(config ?? new() { ["hashing:iterations"] = "1000" }).Build());
        services.AddLogging();
        services.AddDataProtection();
        services.AddSingleton<Hasher>();
        return services.BuildServiceProvider();
    }

    [Fact]
    public void Facade_without_scope_gives_clear_error()
    {
        var error = Assert.Throws<InvalidOperationException>(() => Config.Get<string>("app.name"));
        Assert.Contains("No active service scope", error.Message);
    }

    [Fact]
    public async Task Facade_works_in_background_scope_and_scope_ends_after_run()
    {
        string? name = null;
        await Task.Run(() => ServiceScope.Run(Services(new() { ["app:name"] = "DotBlaze" }), async () =>
        {
            await Task.Yield();
            name = Config.Get<string>("app.name");
        }));

        Assert.Equal("DotBlaze", name);
        Assert.Throws<InvalidOperationException>(() => ServiceScope.Current);
    }

    [Fact]
    public void Config_get_with_fallback_and_set()
    {
        Facade.Swap<IConfiguration>(new ConfigurationBuilder().AddInMemoryCollection().Build());

        Assert.Equal(3, Config.Get("queue.retry", 3));
        Config.Set("queue.retry", "5");
        Assert.Equal(5, Config.Get("queue.retry", 3));
    }

    [Fact]
    public async Task Parallel_fakes_do_not_see_each_other()
    {
        async Task<LogFake> Worker(string message)
        {
            var log = Log.Fake();
            await Task.Delay(50);     // make sure both workers run at the same time
            Log.Info(message);
            await Task.Yield();
            return log;
        }

        var results = await Task.WhenAll(Task.Run(() => Worker("satu")), Task.Run(() => Worker("dua")));

        Assert.Equal(["satu"], results[0].Entries.Select(e => e.Message));
        Assert.Equal(["dua"], results[1].Entries.Select(e => e.Message));
    }

    [Fact]
    public void Log_fake_records_level_channel_and_exception()
    {
        var log = Log.Fake();

        Log.Info("User {Id} login", 7);
        Log.Error(new InvalidOperationException("x"), "Failed to send invoice {Id}", 9);
        Log.Channel("slack").Critical("Disk full");

        log.AssertLogged(e => e is { Level: LogLevel.Information, Message: "User 7 login", Channel: Log.DefaultChannel });
        log.AssertLogged(e => e.Level == LogLevel.Error && e.Exception is InvalidOperationException);
        log.AssertLogged(e => e is { Channel: "slack", Level: LogLevel.Critical });
        Assert.Throws<InvalidOperationException>(() => log.AssertLogged(e => e.Message == "no such log"));
    }

    record Payload(int UserId);

    [Fact]
    public Task Crypt_roundtrip_and_rejects_tampering() => ServiceScope.Run(Services(), () =>
    {
        var token = Crypt.Encrypt(new Payload(1));

        Assert.Equal(new Payload(1), Crypt.Decrypt<Payload>(token));
        Assert.Throws<DecryptException>(() => Crypt.Decrypt<Payload>(token[..^4] + "AAAA"));
        Assert.Throws<DecryptException>(() => Crypt.Decrypt<Payload>("bukan-token"));
        return Task.CompletedTask;
    });

    [Fact]
    public Task Hash_make_check_and_rehash() => ServiceScope.Run(Services(), () =>
    {
        var hashed = Hash.Make("rahasia");

        Assert.NotEqual(hashed, Hash.Make("rahasia"));   // random salt
        Assert.True(Hash.Check("rahasia", hashed));
        Assert.False(Hash.Check("salah", hashed));
        Assert.False(Hash.Check("rahasia", "bukan-hash"));
        Assert.False(Hash.Check("rahasia", null));
        Assert.True(Hash.IsHashed(hashed));
        Assert.False(Hash.IsHashed("rahasia"));
        Assert.False(Hash.NeedsRehash(hashed));
        Assert.True(Hash.NeedsRehash(hashed.Replace("$1000$", "$999$")));
        return Task.CompletedTask;
    });
}

public class ConfigLoaderTest
{
    [Fact]
    public void Loads_files_with_prefix_and_expands_env_from_dotenv()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        var config = Directory.CreateDirectory(Path.Combine(dir, "config")).FullName;
        var envName = "DOTBLAZE_TEST_" + Guid.NewGuid().ToString("N");

        File.WriteAllText(Path.Combine(config, "app.json"), $$"""{ "name": "Demo", "key": "k-${{{envName}}}", "missing": "${DOTBLAZE_NOPE_{{envName}}}" }""");
        File.WriteAllText(Path.Combine(config, "database.json"), """{ "connections": { "sqlite": { "database": "app.db" } } }""");
        File.WriteAllText(Path.Combine(dir, ".env"), $"# comment\n{envName}=\"dari-dotenv\"\n");

        DotEnv.Load(Path.Combine(dir, ".env"));
        var values = ConfigLoader.Load(config);

        Assert.Equal("Demo", values["app:name"]);
        Assert.Equal("k-dari-dotenv", values["app:key"]);
        Assert.Equal("", values["app:missing"]);
        Assert.Equal("app.db", values["database:connections:sqlite:database"]);
    }

    [Fact]
    public void Dotenv_does_not_override_existing_environment()
    {
        var envName = "DOTBLAZE_TEST_" + Guid.NewGuid().ToString("N");
        Environment.SetEnvironmentVariable(envName, "asli");
        var file = Path.GetTempFileName();
        File.WriteAllText(file, $"{envName}=dari-file");

        DotEnv.Load(file);

        Assert.Equal("asli", Environment.GetEnvironmentVariable(envName));
    }
}
