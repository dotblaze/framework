using DotBlaze;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlazePackage]

namespace Courier;

/// <summary>A small package used by the tests: a provider with config defaults and translations, a command, a model, and a migration.</summary>
public sealed class CourierServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["publish/Courier.cs.stub"] = "config/Courier.cs" }, "config", "courier-config");
        Publishes(services, new Dictionary<string, string> { ["lang/en/messages.json"] = "lang/vendor/courier/en/messages.json" }, "courier-lang");
        MergeConfig(config, "courier", new { channel = "mail", retries = 3, greeting = new { title = "Hello" } });
        services.AddSingleton<CourierClient>();
    }

    public override void Boot(WebApplication app) => Lang.AddNamespace("courier", typeof(CourierServiceProvider).Assembly);
}

public sealed class CourierClient(IConfiguration config)
{
    public string Channel => config["courier:channel"]!;
    public int Retries => int.Parse(config["courier:retries"]!);
}

public sealed class CourierPingCommand : Command
{
    public override string Signature => "courier:ping {name=world}";
    public override string Description => "Say hello from the Courier package";

    public override Task<int> Handle()
    {
        Info($"pong {Argument("name")}");
        return Task.FromResult(0);
    }
}

public sealed class MakeCourierLabelCommand : GeneratorCommand
{
    public override string Signature => "make:courier-label {name} {--f|force}";
    public override string Description => "Create a Courier label";
    public override Task<int> Handle() => Generate("app/Courier", "Courier", (ns, name) => $$"""
        namespace {{ns}};

        public sealed class {{name}};
        """);
}

public sealed class Parcel : Model<Parcel>
{
    public long Id { get; set; }
    [Fillable] public string Code { get; set; } = "";
}

[Migration("2026_01_01_000000_create_parcels_table")]
public sealed class CreateParcelsTable : Migration
{
    public override void Up() => Schema.Create("parcels", t =>
    {
        t.Id();
        t.String("code");
    });

    public override void Down() => Schema.DropIfExists("parcels");
}
