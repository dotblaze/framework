# Interactive C# with Tinker

Inspect a running application scope with a C# session. Evaluate a sequence of expressions, recover from a compiler error and preserve session state.

[DotBlaze.Tinker](../src/DotBlaze.Tinker) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Tinker
```

Reference Tinker in the development application and rebuild it. Run `dotblaze tinker` or use the SDK fallback `dotnet run -- tinker` in that project. The evaluator can execute arbitrary C# with application privileges. Use it only from a trusted operator console.

<a name="usage"></a>

## Integration steps

1. Declare `var units = 6;` then evaluate `units * 7`. A statement ending in a semicolon does not print its value. An incomplete block continues on the next line.
2. Use top-level await for application queries. In SampleApp with a migrated database try `await Post.Query().Count()`. Hidden model fields can still be read deliberately in code, so limit operator access.
3. Use `dotblaze tinker --execute="6 * 7"` for a single expression. An evaluation error yields a nonzero exit. In an interactive session use `exit` when finished.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/TinkerGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Tinker;
using Microsoft.Extensions.DependencyInjection;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class TinkerGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var assembly = ServiceScope.Current.GetRequiredService<AppAssembly>();
        var session = new TinkerSession(assembly);
        Assert.True((await session.Evaluate("var units = 6;")).Success);
        Assert.Equal("42", (await session.Evaluate("units * 7")).Output);
        Assert.False((await session.Evaluate("unknownSymbol + 1")).Success);
        Assert.Equal("6", (await session.Evaluate("units")).Output);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~TinkerGuideTest
```

The one-shot command prints `= 42`. The in-process session below retains the original variable after a compiler error. The linked regression test additionally queries application models.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Tinker`. The linked declarations include implementation details and any additional members.

<a name="api-tinkerresult"></a>

### [`TinkerResult`](../src/DotBlaze.Tinker/Tinker.cs)

```text
TinkerResult(bool Success, string Output)
```

<a name="api-tinkersession"></a>

### [`TinkerSession`](../src/DotBlaze.Tinker/Tinker.cs)

```text
TinkerSession(AppAssembly app)
bool IsComplete(string code)
Task<TinkerResult> Evaluate(string code, CancellationToken cancellation = default)
string Format(object? value)
```

<a name="api-tinkercommand"></a>

### [`TinkerCommand`](../src/DotBlaze.Tinker/Tinker.cs)

```text
TinkerCommand(AppAssembly app)
Task<int> Handle()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Name unavailable.** Check that the assembly is referenced, rebuild and restart the session. Use the fully qualified type if imports overlap.
- **No printed result.** Check for a trailing semicolon or an unfinished block. A successful declaration can have an empty output.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/DotBlaze.Tests/TinkerTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/DotBlaze.Tests --filter FullyQualifiedName~TinkerTest.Evaluates
```

[Console](console.md) · [DotBlaze CLI](cli.md)
