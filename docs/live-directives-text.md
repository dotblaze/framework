# live:text

Write plain text from current client state without another HTTP request. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [Use text, not HTML](#use-text-not-html)

<a name="usage-and-behavior"></a>

## Usage and behavior

These directives evaluate JavaScript expressions against the component's **client state**, including pending local edits, without a server round trip. Use property names directly, or `$live.Name`. Client expressions cannot read a server-only computed getter; render computed values in Razor or expose an appropriate ordinary state value.

```html
<div>
    <input live:model="Name" />
    <span live:text="Name + ' — ' + Count + ' items'"></span>
    <section live:show="Open">Details</section>
    <button live:bind:disabled="Busy" live:bind:title="Name">Save</button>
    <button live:bind="({ title: Name, disabled: Busy })">Another button</button>
</div>
```

- `live:text` sets `textContent`, not HTML. It replaces the element's contents; do not place child components inside it.
- `live:show` toggles display while keeping the element in the DOM. Pair it with `live:cloak` to avoid a flash before initialization, and `live:transition` to animate changes.
- `live:bind:attribute` binds one attribute; `live:bind` accepts an object of attribute/value pairs. `false` or `null` removes an attribute; `true` writes an empty boolean attribute. Write expressions and attribute names as trusted application code. Executable bindings such as inline event attributes and unsafe URL schemes are refused. Use `live:text` rather than inserting HTML from user input.

The default build evaluates directive expressions and action arguments as JavaScript. The CSP build uses Alpine's CSP expression syntax for both. Never construct expressions from untrusted input. They are not authorization or validation: enforce both again on the server. Avoid mixing competing bindings on the same attribute/element, such as `live:show` and Alpine `x-show` controlling the same display style.

<a name="use-text-not-html"></a>

## Use text, not HTML

```csharp
public class Greeting : LiveComponent
{
    public string Name { get; set; } = "Reader";
}
```

```html
@model Greeting
<div>
    <label for="name">Name</label>
    <input id="name" live:model="Name" />
    <p live:text="Name"></p>
</div>
```

Typing changes the preview immediately. The server receives the deferred value on the next request. A string containing HTML is displayed literally; do not replace this with raw HTML insertion.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
