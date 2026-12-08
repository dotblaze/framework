using Courier;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

[Collection("database")]
public class PackageTest
{
    [Fact]
    public void Referenced_packages_are_discovered()
    {
        var app = new AppAssembly(typeof(TestApp).Assembly);
        Assert.Contains(typeof(CourierClient).Assembly, app.Assemblies);
        Assert.Contains(typeof(CourierServiceProvider), app.Types(typeof(Provider)));
        Assert.Contains(typeof(CreateParcelsTable), app.Types(typeof(Migration)));
        Assert.Contains(typeof(Parcel), app.Types(typeof(Model<>)));
        Assert.DoesNotContain(typeof(Provider).Assembly, app.Assemblies);   // DotBlaze itself is not a package
    }

    [Fact]
    public void Merged_config_is_a_default_the_app_overrides()
    {
        var config = new ConfigurationManager();
        config.AddInMemoryCollection(new Dictionary<string, string?> { ["courier:retries"] = "5" });
        var services = new ServiceCollection();
        new CourierServiceProvider().Register(services, config);

        Assert.Equal("mail", config["courier:channel"]);
        Assert.Equal("5", config["courier:retries"]);            // the application's value wins
        Assert.Equal("Hello", config["courier:greeting:title"]);  // nested objects become sections
        services.AddSingleton<IConfiguration>(config);
        Assert.Equal(5, services.BuildServiceProvider().GetRequiredService<CourierClient>().Retries);
    }

    [Fact]
    public async Task Package_commands_and_migrations_run()
    {
        var app = await TestApp.Create();
        var output = new StringWriter();
        Assert.Equal(0, await Commands.Run(app.Services, ["courier:ping", "Ada"], output));
        Assert.Contains("pong Ada", output.ToString());

        await app.Run(async () =>   // the package's migration ran with the app's
        {
            await Parcel.Create(new { Code = "P-1" });
            Assert.Equal(1, await Parcel.Query().Where(p => p.Code == "P-1").Count());
        });
    }

    [Fact]
    public async Task Namespaced_translations_come_from_the_package_and_the_app_overrides_them()
    {
        var dir = Directory.CreateTempSubdirectory("dotblaze-lang-").FullName;
        Directory.CreateDirectory(Path.Combine(dir, "vendor", "courier", "id"));
        File.WriteAllText(Path.Combine(dir, "vendor", "courier", "id", "messages.json"), """{ "welcome": "Hai, :name!" }""");
        var app = await TestApp.Create(new() { ["app:lang_path"] = dir, ["app:locale"] = "en", ["app:fallback_locale"] = "en" });

        await app.Run(() =>
        {
            Lang.AddNamespace("courier", typeof(CourierServiceProvider).Assembly);
            Assert.Equal("Welcome, Ada", Lang.Get("courier::messages.welcome", new { name = "Ada" }));
            Assert.Equal("Delivered", Lang.Get("courier::Delivered"));

            Lang.SetLocale("id");
            Assert.Equal("Hai, Ada!", Lang.Get("courier::messages.welcome", new { name = "Ada" }));   // lang/vendor/courier
            Assert.Equal("Terkirim", Lang.Get("courier::Delivered"));
            Assert.Equal("Goodbye", Lang.Get("courier::messages.farewell"));                         // falls back to en
            Assert.True(Lang.Has("courier::messages.welcome"));
            Assert.False(Lang.Has("courier::messages.farewell"));
            Assert.Equal("courier::messages.missing", Lang.Get("courier::messages.missing"));
            return Task.CompletedTask;
        });
    }
}

public class PackageViewTest
{
    [Theory]
    [InlineData("courier::welcome", "/resources/views/vendor/courier/welcome.blade.html")]
    [InlineData("courier::mail.receipt", "/resources/views/vendor/courier/mail/receipt.blade.html")]
    [InlineData("courier::components.alert", "/resources/views/vendor/courier/components/alert.blade.html")]
    [InlineData("posts/index", null)]
    [InlineData("::odd", null)]
    public void Package_view_names_map_to_the_vendor_directory(string name, string? path) =>
        Assert.Equal(path, PackageViewLocationExpander.Path(name));
}
