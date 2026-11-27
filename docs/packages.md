# Package Development

- [Introduction](#introduction)
- [Complete Example: A Discoverable Package Command](#complete-example)
- [Creating a Package](#creating-a-package)
    - [Discovery](#discovery)
- [Service Providers](#service-providers)
- [Resources](#resources)
    - [Configuration](#configuration)
    - [Migrations](#migrations)
    - [Models](#models)
    - [Translations](#translations)
    - [Views](#views)
    - [View Components](#view-components)
    - [Commands](#commands)
- [Testing a Package](#testing-a-package)

<a name="introduction"></a>

<a name="complete-example"></a>

## Complete Example: A Discoverable Package Command

Create a sibling `Acme.Courier` class-library project and use the [package project file](#creating-a-package) below, with the same DotBlaze version as the consuming app. Delete its generated empty `Class1.cs`; use this as the package's complete source (an alternative to the extended provider illustration):

```csharp
// Acme.Courier/CourierPackage.cs
using DotBlaze;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlazePackage]

namespace Acme.Courier;

public sealed class CourierClient(IConfiguration config)
{
    public string Greeting => config["courier:greeting"] ?? "Hello";
}

public sealed class CourierServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        MergeConfig(config, "courier", new { greeting = "Hello" });
        services.AddSingleton<CourierClient>();
    }
}

public sealed class CourierHelloCommand(CourierClient client) : Command
{
    public override string Signature => "courier:hello {name=world}";
    public override Task<int> Handle()
    {
        Line($"{client.Greeting}, {Argument("name")}.");
        return Task.FromResult(0);
    }
}
```

From the parent directory containing `Blog` and `Acme.Courier`:

```shell
dotnet add Blog reference Acme.Courier/Acme.Courier.csproj
dotnet build Blog
```

Then, from `Blog`, run `dotblaze courier:hello Ada`. Expected: `Hello, Ada.` with no manual provider registration. Setting `courier__greeting=Welcome` before startup changes it to `Welcome, Ada.`. Without the assembly attribute, the package's commands/providers are not discovered.

The [repository test package](../tests/DotBlaze.TestPackage/CourierPackage.cs) extends this pattern with a model and migration. Its [package tests](../tests/DotBlaze.Tests/PackageTest.cs) verify discovery, config overrides, commands, migrations, and translations.

<a name="packages-introduction"></a>

## Introduction

Packages are how you add features to DotBlaze. A package can be a small helper library or a whole feature with routes, migrations, views, and commands, like Laravel's packages.

A DotBlaze package is a normal .NET class library. You publish it to NuGet, or to your company's private feed, and the application installs it with `dotnet add package`. The application does not register anything by hand: DotBlaze finds the package's providers, controllers, migrations, models, commands, listeners, policies, and live components.

<a name="creating-a-package"></a>

## Creating a Package

Create a class library that references DotBlaze and the ASP.NET Core shared framework:

```xml
<Project Sdk="Microsoft.NET.Sdk">

  <PropertyGroup>
    <TargetFramework>net10.0</TargetFramework>
    <ImplicitUsings>enable</ImplicitUsings>
    <Nullable>enable</Nullable>
    <PackageId>Acme.Courier</PackageId>
  </PropertyGroup>

  <ItemGroup>
    <FrameworkReference Include="Microsoft.AspNetCore.App" />
    <PackageReference Include="DotBlaze" Version="0.2.0" />
  </ItemGroup>

</Project>
```

Then mark the assembly as a DotBlaze package. Put this line in any file:

```csharp
[assembly: DotBlaze.DotBlazePackage]
```

<a name="discovery"></a>

### Discovery

When the application starts, it looks for marked assemblies in two places:

- The application's `.deps.json` file: every library that depends on DotBlaze.
- The assemblies the application references, followed transitively.

DotBlaze then scans the marked assemblies the same way it scans the application. Because of the first source, a package is found even if the application never uses one of its types in code.

Assemblies without the attribute are not scanned. This includes DotBlaze's own driver packages, such as `DotBlaze.Redis`.

<a name="service-providers"></a>

## Service Providers

A [service provider](providers.md) is the package's entry point. Providers in a package run with the application's own providers, ordered by full type name:

```csharp
using DotBlaze;
using Microsoft.AspNetCore.Builder;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Route = DotBlaze.Route;

namespace Acme.Courier;

public sealed class CourierServiceProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config)
    {
        MergeConfig(config, "courier", new { channel = "mail", retries = 3 });
        services.AddSingleton<CourierClient>();
    }

    public override void Boot(WebApplication app)
    {
        Lang.AddNamespace("courier", typeof(CourierServiceProvider).Assembly);
        Route.Get<CourierStatusController>("/courier/status", c => c.Show);
    }
}
```

Keep the package version aligned with the consuming application. `CourierClient` and `CourierStatusController` are package-owned types; a complete executable package containing services, a command, migrations, views, and translations is linked in the [complete example](#complete-example).

<a name="resources"></a>

## Resources

<a name="configuration"></a>

### Configuration

`MergeConfig` gives the package default configuration values, like Laravel's `mergeConfigFrom`. Call it in `Register`.

```csharp
MergeConfig(config, "courier", new
{
    channel = "mail",
    retries = 3,
    greeting = new { title = "Hello" },   // read as courier:greeting:title
});
```

These defaults have the lowest priority. The application can override any of them in:

- its own `config/Courier.cs` class (`CourierConfig : ConfigFile`, see [Configuration](configuration.md#configuration-files))
- `.env` or environment variables (`courier__retries=5`)
- command-line arguments

The application's class only needs the keys it changes. Config classes are only discovered in the application assembly, so a package cannot ship one; it gives its defaults with `MergeConfig`. Read the values with `Config.Get("courier.retries")` or by injecting `IConfiguration`.

<a name="migrations"></a>

### Migrations

[Migrations](migrations.md) in a package run with the application's own migrations, ordered by their `[Migration]` name. Give them names that describe the package, so they do not collide with the application's migrations:

```csharp
[Migration("2026_01_01_000000_create_courier_parcels_table")]
public sealed class CreateCourierParcelsTable : Migration
{
    public override void Up() => Schema.Create("courier_parcels", t =>
    {
        t.Id();
        t.String("code");
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("courier_parcels");
}
```

<a name="models"></a>

### Models

[Models](models.md) in a package are registered on their connection like the application's own. Their tables follow the usual naming conventions, unless the model sets `[Table("...")]`.

<a name="translations"></a>

### Translations

Ship translations inside the assembly as embedded resources, laid out like the application's `lang` directory:

```xml
<ItemGroup>
  <EmbeddedResource Include="lang\**\*.json" LogicalName="lang/%(RecursiveDir)%(Filename)%(Extension)" />
</ItemGroup>
```

Register them in `Boot` under a namespace. Then use the namespace, followed by `::`, in front of the key:

```csharp
Lang.AddNamespace("courier", typeof(CourierServiceProvider).Assembly);

Lang.Get("courier::messages.welcome", new { name = "Ada" });   // lang/{locale}/messages.json
Lang.Get("courier::Delivered");                                  // lang/{locale}.json
```

Use `Lang.AddNamespace("courier", directory)` to load the translations from a directory instead.

The application can override single lines in `lang/vendor/courier`. It uses the same layout, for example `lang/vendor/courier/id/messages.json`. If a line is missing from both the override and the package, it falls back to `app.fallback_locale`, as usual. See [Localization](localization.md).

<a name="views"></a>

### Views

A view name with a namespace, `courier::welcome`, means `resources/views/vendor/courier/welcome.cshtml`. As with other view names, dots separate directories: `courier::mail.receipt` is `vendor/courier/mail/receipt.cshtml`.

```csharp
return View("courier::welcome", model);
```

A package ships its views in a [Razor class library](https://learn.microsoft.com/aspnet/core/razor-pages/ui-class). Use `<Project Sdk="Microsoft.NET.Sdk.Razor">` and add `<AddRazorSupportForMvc>true</AddRazorSupportForMvc>`, then put the views under `resources/views/vendor/courier/`.

To customize a view, the application puts its own file at the same path. ASP.NET Core uses the application's view when both exist.

<a name="view-components"></a>

### View Components

Anonymous [components](views.md#components) work the same way. `<x-courier::alert>` renders `resources/views/vendor/courier/components/alert.cshtml`:

```html
<x-courier::alert type="warning">Your parcel is late.</x-courier::alert>
```

<a name="commands"></a>

### Commands

[Console commands](console.md) in a package are added to the application's `dotblaze` commands and show up in `dotblaze list`:

```csharp
public sealed class CourierPingCommand : Command
{
    public override string Signature => "courier:ping {name=world}";
    public override string Description => "Check the courier service";

    public override Task<int> Handle()
    {
        Info($"pong {Argument("name")}");
        return Task.FromResult(0);
    }
}
```

[Controllers](controllers.md), [event listeners](events.md), [policies](authorization.md), and [live components](live.md) in a package are discovered too. Map a package's routes to its controllers from the provider's `Boot` method, as in the example above.

<a name="testing-a-package"></a>

## Testing a Package

Test a package in a small host application that references it. Use [`DotBlaze.Testing`](testing.md) to run requests and database assertions against that application.

The framework's own tests use this setup. `tests/DotBlaze.TestPackage` is a package with a provider, merged configuration, embedded translations, a command, a model, and a migration, and `tests/DotBlaze.Tests/PackageTest.cs` tests each of them.
