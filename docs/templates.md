# Application, package and Panel templates

Choose a project template for a new web application, a solution template for a reusable package or an item template to add a provider inside an existing application.

[DotBlaze.Templates](../templates) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Choose the output location](#integration)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. Run in a terminal with the SDK on PATH.

```shell
dotnet new install DotBlaze.Templates
```

Use the SDK and template package from the same framework line. Inspect `dotnet new list dotblaze` to confirm `dotblaze-app`, `dotblaze-package` and `dotblaze-panel`. Each command below has a different output location.

<a name="usage"></a>

## Integration steps

1. For a web app, choose a C# root namespace. The raw SDK template creates the project. The CLI wrapper additionally initializes the local environment and key. Use the wrapper for the Vue or React option.
2. For a library, keep the generated solution, source and small consumer test together. Verify discovery before publishing a package to any feed.
3. For a Panel provider, first reference DotBlaze.Panel and configure login. Pass the existing app namespace as the template name. Configure the access rule and avoid duplicate admin providers.

<a name="complete-example"></a>

## Complete example

Run each example from a clean parent directory. The first command specifies both the output path and application namespace. Set up the environment file following [installation](installation.md) before running the web host.

```shell
dotnet new dotblaze-app -n Inventory -o Inventory
dotnet build Inventory/Inventory.csproj
```

Create a different solution next to Inventory for a reusable package. The package template generates a library, a host and tests. The test host deliberately relies on discovery.

```shell
dotnet new dotblaze-package -n Acme.Courier -o Acme.Courier
dotnet test Acme.Courier/Acme.Courier.slnx
dotnet pack Acme.Courier/src/Acme.Courier -c Release -o artifacts
```

The [package source](../templates/dotblaze-package/src/ExamplePackage/Package.cs) demonstrates a service registered by the provider. In the generated solution, change the message in `Acme.Courier/src/Acme.Courier/Package.cs` only together with its test. A minimal consumer of that public service looks like this.

```csharp
using Acme.Courier;

public static class Welcome
{
    public static string ForCustomer(Greeting service, string name)
        => service.Hello(name);
}
```

Pass a resolved `Greeting` with the name Ada to get `Hello, Ada.`. In a separate application, reference the packed library first. See [package development](packages.md) for testing a NuGet consumer.

Finally, add a Panel provider inside Inventory. Inspect the dry run before generating the file.

```shell
cd Inventory
dotnet add package DotBlaze.Panel
dotnet new dotblaze-panel -n Inventory -o app/Providers/Panel --dry-run
dotnet new dotblaze-panel -n Inventory -o app/Providers/Panel
dotnet build
```

Read the [item template instructions](../templates/dotblaze-panel/README.md) before allowing users to access the panel.

The application builds. The library test exercises automatic provider discovery and packing writes a local artifact. The Panel item starts with a deny-by-default access rule and supplies no accounts, migrations or demo resources.

<a name="integration"></a>

## Choose the output location

| Template | What `-n` controls | Where to point `-o` | First verification |
| --- | --- | --- | --- |
| `dotblaze-app` | Application project and namespace | A new application folder | Build the generated project file. |
| `dotblaze-package` | Library name and namespace | A new solution folder | Run the generated solution tests, then pack the library project. |
| `dotblaze-panel` | Existing application namespace | The provider directory inside the host | Inspect `--dry-run` output and build the host after generation. |

For example, if the application folder is `store-web` and the root namespace is `Store.Web`, run `dotnet new dotblaze-panel -n Store.Web -o app/Providers/Panel --dry-run` from `store-web`. Check that the listed files belong inside that project. If a provider already exists, review its access rule before generating another one.

<a name="troubleshooting"></a>

## Troubleshooting

- **No template found.** Check the installed template package in this SDK environment. Installing only the CLI does not install SDK templates.
- **Wrong provider namespace.** Pass the host root namespace with the name option. Preview output with `--dry-run` and inspect the destination before writing files.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/DotBlaze.Cli.Tests/CliTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/DotBlaze.Cli.Tests --filter FullyQualifiedName~GeneratorTest.Finds_the_app
```

[DotBlaze CLI](cli.md) · [Packages](packages.md) · [Panel](panel.md) · [Installation](installation.md)
