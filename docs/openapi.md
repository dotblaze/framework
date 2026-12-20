# OpenAPI contracts

Turn explicitly versioned application routes into a machine-readable contract. Check the emitted document against actual controller behavior before handing it to a client generator.

[DotBlaze.OpenApi](../src/DotBlaze.OpenApi) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

This package is a [local preview](package-directory.md#local-previews). Use a feed containing matching builds. Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.OpenApi
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.OpenApi/DotBlaze.OpenApi.csproj
```

Use [the API routes](../samples/SampleApp/routes/api.cs) and [document actions](../samples/SampleApp/app/Http/Controllers/Api/DocumentsController.cs) as the concrete registration example. In SampleApp run `dotblaze openapi:json` to inspect the document.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Register the endpoint inside `Route.Version`. Apply `Contract` to the action with a JSON response schema. Provide an explicit request schema when inference cannot represent the handler.
2. Use `RequestSchema.Infer` for supported form rules. Inspect warnings and set `ValidationError` on the attribute for custom validation responses. Keep authorization middleware on the real route.
3. Parse the output in a test before publishing. Compare status codes and body shape with requests from authenticated, unauthorized and invalid clients. Keep both versions in the document during migration.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/OpenApiGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.OpenApi;
using System.Text.Json;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class OpenApiGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var output = new StringWriter();
        Assert.Equal(0, await Artisan.Call("openapi:json", output));
        using var document = JsonDocument.Parse(output.ToString());
        var root = document.RootElement;
        Assert.Equal("3.0.3", root.GetProperty("openapi").GetString());
        var route = root.GetProperty("paths").GetProperty("/api/v1/teams/{teamId}/documents");
        Assert.True(route.TryGetProperty("post", out _));
        var schema = RequestSchema.Infer(typeof(SampleApp.Requests.PostRequest), _ => { });
        Assert.Contains("maxLength", schema);
        Assert.Contains("required", schema);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OpenApiGuideTest
```

The generated document declares OpenAPI 3.0.3 and contains the versioned document route. The inferred post schema contains required properties and a maximum length. The linked integration test checks actual responses as well.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.OpenApi`. The linked declarations include implementation details and any additional members.

<a name="api-contractattribute"></a>

### [`ContractAttribute`](../src/DotBlaze.OpenApi/OpenApi.cs)

```text
ContractAttribute(string response, string? request = null)
```

<a name="api-openapicommand"></a>

### [`OpenApiCommand`](../src/DotBlaze.OpenApi/OpenApi.cs)

```text
Task<int> Handle()
string Generate(IEnumerable<RouteDefinition> routes, Action<string> warning)
```

<a name="api-requestschema"></a>

### [`RequestSchema`](../src/DotBlaze.OpenApi/RequestSchema.cs)

```text
string Infer(Type request, Action<string> warning)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Missing path.** Check version registration and action metadata. Use the normalized path parameter in the lookup, including braces.
- **Schema differs from response.** Check conditional projection, custom 422 handling and inferred request rules. Update the contract and the response assertions together.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Api_replays
```

[Routing](routing.md) · [Validation](validation.md) · [Api tokens](api-tokens.md)
