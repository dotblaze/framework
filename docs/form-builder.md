# Versioned forms and answers

Publish a form with a conditional amount, reject forged hidden values and read older answers after the schema changes.

[DotBlaze.FormBuilder](../src/DotBlaze.FormBuilder) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [Publish a form and retain the original answers](#integration)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and use the same DotBlaze 1.5.x version for all first-party packages. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.FormBuilder
```

If you are developing against the framework source, choose a project reference instead. From the repository root, replace `path/to/App.csproj` with the path to your application.

```shell
dotnet add path/to/App.csproj reference src/DotBlaze.FormBuilder/DotBlaze.FormBuilder.csproj
```

Direct project dependencies include [DotBlaze.Settings](../src/DotBlaze.Settings). Keep their versions aligned with the host.

Apply Settings migrations. Choose an authorized scope and form name. The [form editor](../src/DotBlaze.FormBuilder/editor.js) handles draft changes in the browser. Restrict the publish endpoint to authorized editors.

When upgrading, back up Settings and upgrade all form readers and writers together before publishing again. No schema migration is required.

Names can use up to 122 lowercase ASCII letters, digits, dots, underscores or hyphens. New snapshots normally use the `formv.` prefix. If the full Settings key exceeds 128 characters, FormBuilder stores a digest of the name under `formv-hash.` or `answers-hash.`. Shorter keys stay unchanged. A successful `Read(n)` returns the requested form revision in `Revision` even for legacy snapshots.

Existing snapshots under `forms.` remain readable. If a name such as `ticket.1` matches a legacy snapshot of `ticket`, its independent publication uses `formp.`. Older builds cannot read these new keys.

For a new host, review the [migration setup](migrations.md) and run `dotblaze migrate` (SDK fallback `dotnet run -- migrate`) against a development database. The test host prepares its own schema.

<a name="usage"></a>

## Integration steps

1. Place a controlling field before its dependent field. Here `amount` is required only when `kind` equals paid. Keep draft changes local until explicit publication.
2. Render the published revision and submit that revision with the answers. Use `Submit` with your persistence callback or `Store` for package-managed answers.
3. Use `Find` under the authorized scope and read the schema by the answer revision. Preserve old field identifiers and display historical answers using their original schema.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/FormBuilderGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) provides a scoped application through `app.Run`. In an application, put the operation in a request or job with the same services.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.FormBuilder;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class FormBuilderGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public Task Exercise() => app.Run(async () =>
    {
        var form = new Form("tenant", "ticket");
        await form.Publish([new("kind", "text", true), new("amount", "integer", true, "kind", "paid")], 0);
        await Assert.ThrowsAsync<ArgumentException>(() => form.Submit(1, new() { ["kind"] = "free", ["amount"] = "1" }, _ => Task.CompletedTask));
        var answer = await form.Submit(1, new() { ["kind"] = "free" }, _ => Task.CompletedTask);
        var response = await form.Store(1, new() { ["kind"] = "free" });
        await form.Publish([new("title", "text", true)], 1);
        Assert.Equal("free", (await form.Find(response))!.Values["kind"]);
        Assert.Null(await new Form("other", "ticket").Find(response));
        await Assert.ThrowsAsync<DotBlaze.Settings.StaleSettingException>(() => form.Store(1, new()));
        Assert.Equal(2, (await form.Read(answer.Revision)).Value.Length);
    });
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~FormBuilderGuideTest
```

A free request cannot include an amount. The saved answer remains readable after the title-only schema replaces the original. A separate tenant cannot find it. A stale submission fails.

<a name="integration"></a>

## Publish a form and retain the original answers

The [SampleApp routes](../samples/SampleApp/routes/web.cs) are available in Development and Testing. Sign in as a verified team member. Prefix each path below with `/_tools/{teamId}` for that team. Follow the [client module](../samples/SampleApp/wwwroot/js/team-tools.js) to send the session cookie and `RequestVerificationToken` on writes. The [controller](../samples/SampleApp/app/Http/Controllers/ToolsController.cs) checks access on each request.

As the team administrator, read `GET /schema` and use its top-level `revision`. For an unpublished form with revision zero, send this body to `POST /schema`.

```json
{
  "revision": 0,
  "fields": [
    { "name": "contact", "type": "text", "required": true },
    { "name": "address", "type": "email", "required": true,
      "dependsOn": "contact", "equalsValue": "email" }
  ]
}
```

Read the schema again after publication. If the new revision is 1, a member can send the following to `POST /answers`.

```json
{ "revision": 1, "values": { "contact": "email", "address": "ada@example.test" } }
```

Save the returned `id`. Open `GET /answers/{id}` as the author or a reviewer. The response pairs the answer with the fields from its original revision, even after another publication.

- With `contact` set to `phone`, omit `address` entirely. A hidden field, even an empty one, causes HTTP 422. Integer fields also travel as strings.
- Place dependencies before their children. Use at most 64 fields with distinct names of up to 100 characters. Limit submitted values to 1,000 characters each.
- On HTTP 409, reload the schema, retain values only for fields still visible and ask the user to review the updated form before resubmission.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.FormBuilder`. The linked declarations include implementation details and any additional members.

<a name="api-field"></a>

### [`Field`](../src/DotBlaze.FormBuilder/FormBuilder.cs)

```text
Field(string Name, string Type, bool Required, string? DependsOn = null, string? EqualsValue = null)
```

<a name="api-answer"></a>

### [`Answer`](../src/DotBlaze.FormBuilder/FormBuilder.cs)

```text
Answer(long Revision, Dictionary<string, string> Values)
```

<a name="api-form"></a>

### [`Form`](../src/DotBlaze.FormBuilder/FormBuilder.cs)

```text
Form(string scope, string name)
Task Publish(Field[] fields, long revision)
Task<SettingValue<Field[]>> Read(long? revision = null)
Task<Guid> Store(long revision, Dictionary<string, string> input)
Task<Answer?> Find(Guid id)
Task<Answer> Submit(long revision, Dictionary<string, string> input, Func<Answer, Task> save)
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Hidden field rejected.** Remove keys that are no longer visible from the payload. Server validation remains authoritative.
- **Revision changed.** Reload the published schema and show the differences before accepting input again. Do not reinterpret old answers using new fields.
- **Legacy form history was overwritten.** Reading a legacy snapshot with multiple writes raises `InvalidDataException`. Recover the original fields from a trusted backup and verify the affected answers before resuming historical reads.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/OperationsTest.Packages.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~OperationsTest.Flags_translations
```

[Typed settings and revisions](settings.md) · [Editable data grids](data-grid.md) · [Operations](operations.md)
