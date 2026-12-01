using DotBlaze;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlazePackage]

namespace ExamplePackage;

/// <summary>The package's example service.</summary>
public sealed class Greeting
{
    /// <summary>Greet a caller.</summary>
    public string Hello(string name) => $"Hello, {name}.";
}

/// <summary>Discovered automatically by consuming applications.</summary>
public sealed class PackageServiceProvider : Provider
{
    /// <inheritdoc />
    public override void Register(IServiceCollection services, IConfiguration config) => services.AddSingleton<Greeting>();
}

/// <summary>A command using the discovered provider's service.</summary>
public sealed class HelloCommand(Greeting greeting) : Command
{
    /// <inheritdoc />
    public override string Signature => "ExamplePackage:hello {name=world}";
    /// <inheritdoc />
    public override string Description => "Greet someone from the package";

    /// <inheritdoc />
    public override Task<int> Handle()
    {
        Line(greeting.Hello(Argument("name") ?? "world"));
        return Task.FromResult(0);
    }
}
