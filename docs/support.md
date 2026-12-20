# Property paths and scalar values

Read an explicitly declared nested field and convert posted text to a typed value. This package supplies the property-path API used by declarative components.

[DotBlaze.Support](../src/DotBlaze.Support) · [Package directory](package-directory.md)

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
dotnet add package DotBlaze.Support
```

No provider registration or migration is required. Declare property paths in code. Map public field names to an allowlist and authorize the record before reading it.

<a name="usage"></a>

## Integration steps

1. Resolve the exact public property names on the declared type. Indexers and unknown members are rejected. Reading through a null intermediate value returns null.
2. Use `Format` for invariant transport and `Convert` for supported scalar types. Validate required fields separately from conversion.
3. For filtering start with an authorized query, select a predefined path and use `WhereEquals`. Never let a request choose an arbitrary property expression.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/SupportGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. This example uses the test project for assertions and needs no running web server.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Support;

namespace SampleApp.Tests;

public sealed class SupportGuideTest
{
    [Fact]
    public void Exercise()
    {
        var row = new { Owner = new { Name = "Ada" } };
        Assert.Equal("Ada", PropertyPath.Read(row, "Owner.Name"));
        Assert.Null(PropertyPath.Convert("", typeof(int?)));
        var day = PropertyPath.Convert("2026-12-01", typeof(DateOnly));
        Assert.Equal("2026-12-01", PropertyPath.Format(day));
        Assert.Throws<ArgumentException>(() => PropertyPath.Read(row, "Owner.Unknown"));
        Assert.Throws<FormatException>(() => PropertyPath.Convert("truthy", typeof(bool)));
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~SupportGuideTest
```

The nested value resolves to Ada. Empty nullable input becomes null and the date round-trips in ISO form. Missing properties and invalid booleans are rejected.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Support`. The linked declarations include implementation details and any additional members.

<a name="api-propertypath"></a>

### [`PropertyPath`](../src/DotBlaze.Support/PropertyPath.cs)

```text
PropertyInfo[] Resolve(Type type, string path)
object? Read(object record, string path)
Expression Access(Expression parameter, string path)
string Format(object? value)
object? Convert(string value, Type destination)
Query<T> WhereEquals<T>(Query<T> query, string path, object? value)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Unknown property.** Check casing, property accessibility and each segment. Use a stable mapping when renaming model properties.
- **Conversion failed.** Validate incoming values before persistence. Send invariant numbers and ISO dates. Preserve invalid text for correction in the UI.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/PanelLiveTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelLiveTest.Field_conversion
```

[Panel forms](panel-forms.md) · [Panel tables](panel-tables.md)
