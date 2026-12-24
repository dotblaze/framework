# DotBlaze CLI

Create a new project, generate a custom application command and validate both successful and invalid input. Use the CLI for project operations and the application dispatcher for runtime commands.

[DotBlaze.Cli](../src/DotBlaze.Cli) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Command reference for scripts](#integration)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. Run in a terminal with the SDK on PATH.

```shell
dotnet tool install --global DotBlaze.Cli
dotblaze --version
```

`--version` and `-V` report the installed CLI version without looking for a project or starting the application.

Install matching templates with `dotnet new install DotBlaze.Templates`. Check `dotnet --version`, `dotnet tool list --global` and `dotnet new list dotblaze`. Update an existing tool with `dotnet tool update --global DotBlaze.Cli` when appropriate.

<a name="usage"></a>

## Integration steps

1. Run `dotblaze new` from the parent directory. It invokes the app template, copies the environment example if needed and supplies an application key. Keep the generated environment private.
2. Run generators inside the project. Use `dotblaze list` to see available commands. Some commands appear only when the corresponding package is referenced.
3. Build before using `dotblaze doctor --json --connect`. The optional connection check reads migration status. Inspect the version, ok flag and individual checks. Without `--connect` the migration check is skipped.

<a name="complete-example"></a>

## Complete example

In an empty parent directory with the templates installed, create the application and generate the command.

```shell
dotblaze new Catalog
cd Catalog
dotblaze make:command CountBoxesCommand --command=stock:boxes
```

Replace `app/Commands/CountBoxesCommand.cs` with this file. The signature declares one required positional argument. The calculation promotes the box count to a long before multiplication.

```csharp
namespace Catalog.Commands;

public class CountBoxesCommand : DotBlaze.Command
{
    public override string Signature => "stock:boxes {boxes}";
    public override string Description => "Count items packed six per box";

    public override Task<int> Handle()
    {
        if (!int.TryParse(Argument("boxes"), out var boxes) || boxes < 0)
        {
            Error("Expected a nonnegative box count.");
            return Task.FromResult(1);
        }
        Line((6L * boxes).ToString(System.Globalization.CultureInfo.InvariantCulture));
        return Task.FromResult(0);
    }
}
```

Run each invocation separately from the Catalog directory. The last invocation intentionally fails.

```shell
dotnet build
dotblaze list
dotblaze stock:boxes 7
dotnet run --no-build -- stock:boxes 7
dotblaze stock:boxes invalid
```

The CLI forwards the first successful call to the application. The SDK fallback exercises the same dispatcher against the existing build.

The valid command prints 42 and exits with zero. The invalid input prints a validation message and exits with one. If you chose a different project name, update the namespace as well.

<a name="integration"></a>

## Command reference for scripts

| Goal | Command | Working directory and result |
| --- | --- | --- |
| Create a Vue or React app | `dotblaze new Catalog --spa=inertia-vue` | Use an empty destination. Choose `inertia-vue` or `inertia-react` for [Inertia](inertia.md#installation), or `vue` or `react` for [DotBlaze Visit](operations.md#spa-starters). |
| Inspect available commands | `dotblaze list` | Run in the app. Check the registered signature before generating or invoking a command. |
| Develop in Docker | `dotblaze sail:install`, then `dotblaze sail up` | See [Sail](sail.md). |
| Collect diagnostics | `dotblaze doctor --json` | Run in the app. Inspect the reported checks. Add `--connect` only when the intended database is configured. |
| Run the development server | `dotblaze serve --watch` | Run in the app. The process stays active and watches changes including Blade files. |
| Run the compiled command | `dotnet run --no-build -- stock:boxes 7` | Run in the app after a successful build. Rebuild after changing the command source. |

The [CLI dispatcher](../src/DotBlaze.Cli/Cli.cs) forwards application command arguments. In automation, capture the process exit code immediately. In PowerShell use `$LASTEXITCODE` after the native command. Treat an unexpected nonzero code as a failed step and retain the diagnostic output.

<a name="troubleshooting"></a>

## Troubleshooting

- **Command already exists.** Inspect the generated file and existing command signatures. Rerunning generators against edited files can return an overwrite error.
- **Doctor reports an error.** Use its check name and advice to distinguish missing assets, inaccessible storage, configuration and pending migrations. A new project may still need its frontend build.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/DotBlaze.Cli.Tests/CliTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/DotBlaze.Cli.Tests --filter FullyQualifiedName~GeneratorTest.Generated_code_compiles
```

[Application, package and Panel templates](templates.md) · [Console](console.md) · [Interactive C# with Tinker](tinker.md)
