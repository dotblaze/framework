# Testing

Test component state and effects over HTTP, then use browser tests for DOM behavior, keyboard interaction, and navigation.

- [HTTP component tests](#http-component-tests)
- [Complete counter test](#complete-counter-test)

<a name="http-component-tests"></a>

## HTTP component tests

`DotBlaze.Testing` drives a component over HTTP the way live.js does, like Livewire's `Livewire::test`: it reads the component's snapshot from a page, sends updates and calls to `/_live/update`, and checks the returned state, HTML, errors, and effects:

```csharp
var counter = await app.Client().Live("/", "counter");
await counter.Call("Increment");
counter.AssertSet("Count", 1).AssertSee("1");

var form = await app.Client().ActingAs(user).Live("/posts/create", "post-form");
await form.Set(new { Title = "" });
form.AssertHasErrors("Title");
```

See [Testing Live Components](http-tests.md#testing-live-components) for every method. `tests/Browser/live.dom.js` checks DOM morphing; `live.features.js` checks browser behavior against deterministic HTTP fixtures. `live.directives.js` covers the directive reference, scoped CSS boundaries, Teleport/Alpine lifecycle, pointer/keyboard sorting, downloads, and streaming success/error/cancellation. `live.e2e.js` drives the running sample end to end. `live.server-features.e2e.js` exercises computed caching/invalidation, scoped styles, directives, Teleport, real downloads, and incremental streaming against the real `/_live` endpoints (no HTTP mocks). All five run with `npm test` in `tests/Browser` (job `browser` in CI). The sample must run in `Testing` (`APP_ENV=Testing`); the feature fixture at `/_testing/live-features` is not routed in other environments. Use a separate test database/storage, `mail.default=log`, `queue.default=sync`, and pass `BASE_URL` and `SERVER_LOG` to the browser tests. Optional `E2E_SCREENSHOT` saves the feature page screenshot. The server-side `LiveComputedStylesTest` and `LiveEffectsTest` cover computed invalidation/isolation, styles, download validation, signed snapshots, incremental output, and stream failures.

<a name="complete-counter-test"></a>

## Complete counter test

In the [Blog template](examples.md#sample-conventions), create:

```csharp
// app/Live/DocumentationCounter.cs
using DotBlaze;

namespace Blog.LiveComponents;

public class DocumentationCounter : LiveComponent
{
    public int Count { get; set; }
    public void Increment() => Count = checked(Count + 1);
    public void Reset() => Count = 0;
}
```

```html
<!-- resources/views/live/documentation-counter.blade.html -->
@model Blog.LiveComponents.DocumentationCounter
<section>
    <p role="status">Count: {{ Model.Count }}</p>
    <button type="button" live:click="Increment">Add one</button>
    <button type="button" live:click="Reset">Reset</button>
    <span live:loading>Updating...</span>
</section>
```

Add `<live:documentation-counter />` inside the home page's content section. The generated layout already renders `{{ Live.Scripts() }}` and `_ViewImports.blade.html` enables DotBlaze tag helpers. Run `dotnet build` and `dotblaze serve`; clicking “Add one” changes the count without reloading the page.

In a test method using the [Blog test project](examples.md#automated-http-tests):

```csharp
using var app = new DotBlaze.Testing.TestApp<Program>();
var counter = await app.Client().Live("/", "documentation-counter");
await counter.Call("Increment");
counter.AssertSet("Count", 1);
await counter.Call("Reset");
counter.AssertSet("Count", 0);
```

`Count` is intentionally client-editable demo state. For a record-editing component, lock the record identity and authorize each action; use the [sample post form](../samples/SampleApp/app/Live/PostForm.cs) as the complete model-backed example.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
