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
    static readonly string EnvName = "DOTBLAZE_TEST_" + Guid.NewGuid().ToString("N");

    static Microsoft.Extensions.Hosting.IHostEnvironment Host(string? root = null, string name = "Development") =>
        new Microsoft.Extensions.Hosting.Internal.HostingEnvironment
        {
            ContentRootPath = root ?? Directory.CreateTempSubdirectory().FullName,
            EnvironmentName = name,
        };

    class AppConfig : ConfigFile
    {
        public override object Values() => new
        {
            name = "Demo",
            key = "k-" + Env(EnvName),
            missing = Env("DOTBLAZE_NOPE_" + EnvName),
            fallback = Env("DOTBLAZE_NOPE_" + EnvName, "dipakai"),
            debug = Env(EnvName + "_BOOL", false),
            port = Env(EnvName + "_INT", 80),
            env = IsDevelopment ? "dev" : "prod",
            storage = BasePath("storage"),
            @default = "sqlite",
        };
    }

    class DatabaseConfig : ConfigFile
    {
        public override object Values() => new
        {
            connections = new { sqlite = new { database = "app.db" } },
            queues = new[] { "high", "default" },
            supervisors = new Dictionary<string, object> { ["supervisor-1"] = new { max_processes = 3 } },
        };
    }

    class MyServicesConfig : ConfigFile
    {
        public override object Values() => new { enabled = true };
    }

    class RenamedConfig : ConfigFile
    {
        public override string Section => "my_services";
        public override object Values() => new { enabled = false };
    }

    class BadIntConfig : ConfigFile
    {
        public override object Values() => new { port = Env(EnvName + "_BAD", 1) };
    }

    [Fact]
    public void Loads_config_classes_under_their_section_with_env_from_dotenv()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(dir, ".env"), $"# comment\n{EnvName}=\"dari-dotenv\"\n{EnvName}_BOOL=yes\n{EnvName}_INT=8080\n");
        DotEnv.Load(Path.Combine(dir, ".env"));

        var values = ConfigLoader.Load([typeof(AppConfig), typeof(DatabaseConfig)], Host(dir));

        Assert.Equal("Demo", values["app:name"]);
        Assert.Equal("k-dari-dotenv", values["app:key"]);
        Assert.False(values.ContainsKey("app:missing"));
        Assert.Equal("dipakai", values["app:fallback"]);
        Assert.Equal("true", values["app:debug"]);
        Assert.Equal("8080", values["app:port"]);
        Assert.Equal("dev", values["app:env"]);
        Assert.Equal(Path.Combine(dir, "storage"), values["app:storage"]);
        Assert.Equal("sqlite", values["APP:DEFAULT"]);
        Assert.Equal("app.db", values["database:connections:sqlite:database"]);
        Assert.Equal("default", values["database:queues:1"]);
        Assert.Equal("3", values["database:supervisors:supervisor-1:max_processes"]);
        Assert.Contains(EnvName, ConfigLoader.ReadVariables.Keys);
    }

    [Fact]
    public void Config_classes_can_branch_on_the_environment()
    {
        var values = ConfigLoader.Load([typeof(AppConfig)], Host(name: "Production"));

        Assert.Equal("prod", values["app:env"]);
    }

    [Fact]
    public void Section_defaults_to_snake_case_class_name_and_can_be_overridden()
    {
        Assert.Equal("true", ConfigLoader.Load([typeof(MyServicesConfig)], Host())["my_services:enabled"]);
        Assert.Equal("false", ConfigLoader.Load([typeof(RenamedConfig)], Host())["my_services:enabled"]);

        var duplicate = Assert.Throws<InvalidOperationException>(() => ConfigLoader.Load([typeof(MyServicesConfig), typeof(RenamedConfig)], Host()));
        Assert.Contains("my_services", duplicate.Message);
    }

    [Fact]
    public void Invalid_env_values_name_the_variable()
    {
        Environment.SetEnvironmentVariable(EnvName + "_BAD", "abc");

        var error = Assert.Throws<InvalidOperationException>(() => ConfigLoader.Load([typeof(BadIntConfig)], Host()));

        Assert.Contains(EnvName + "_BAD", error.Message);
    }

    [Fact]
    public void Old_json_config_files_are_rejected_with_a_migration_hint()
    {
        var dir = Directory.CreateTempSubdirectory().FullName;
        File.WriteAllText(Path.Combine(Directory.CreateDirectory(Path.Combine(dir, "config")).FullName, "app.json"), "{}");

        var error = Assert.Throws<InvalidOperationException>(() => ConfigLoader.Load([typeof(AppConfig)], Host(dir)));

        Assert.Contains("config/app.json", error.Message);
        Assert.Contains("ConfigFile", error.Message);
    }

    [Fact]
    public void Environment_variables_override_config_classes()
    {
        var configuration = new ConfigurationBuilder()
            .AddInMemoryCollection(ConfigLoader.Load([typeof(AppConfig)], Host()))
            .AddInMemoryCollection(new Dictionary<string, string?> { ["app:name"] = "Override" })
            .Build();

        Assert.Equal("Override", configuration["app:name"]);
        Assert.Equal("sqlite", configuration["app:default"]);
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
