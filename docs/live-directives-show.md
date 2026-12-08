# live:show

Toggle display without removing the element from the DOM. Use this directive inside a Live component with `Live.Scripts()` in the page layout. DotBlaze uses `live:`, not `wire:`.

- [Usage and behavior](#usage-and-behavior)
- [State and initial flash](#state-and-initial-flash)

<a name="usage-and-behavior"></a>

## Usage and behavior

These directives evaluate JavaScript expressions against the component's **client state**, including pending local edits, without a server round trip. Use property names directly, or `$live.Name`. Client expressions cannot read a server-only computed getter; render computed values in Blade or expose an appropriate ordinary state value.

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

<a name="state-and-initial-flash"></a>

## State and initial flash

```csharp
public bool Open { get; set; }
```

```html
<button type="button" live:click="$toggle('Open')">Toggle details</button>
<section live:cloak live:show="Open" live:transition>Details</section>
```

Place the property on the owning component. `$toggle` commits to the server; Alpine can instead change local state and commit later. Hidden markup is still delivered to the browser, so do not hide confidential content instead of authorizing its rendering.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
