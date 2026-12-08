# @teleport

**Use `<template live:teleport="selector">`; DotBlaze does not implement an `@teleport` Blade block.** The HTML directive works in both Blade and Razor component views.

- [Supported markup](#supported-markup)
- [Blade example](#blade-example)

<a name="supported-markup"></a>

## Supported markup

Render markup elsewhere in the document while keeping it owned by the originating Live component:

```html
<div>
    <button type="button" live:click="$toggle('Open')">Open details</button>
    <template live:teleport="body">
        <section live:show="Open" role="region" aria-label="Details">
            <p live:text="Title"></p>
            <button type="button" live:click="$set('Open', false)">Close</button>
        </section>
    </template>
</div>
```

The target is a CSS selector and must exist. Use `live:teleport` on a `<template>`; its contents appear at the destination, not inside the original component root. Actions, models, refs, and client bindings inside remain associated with the originating component. Removing the template/component or navigating away must remove its teleported content too.

Use stable `live:key` values when conditionally rendering multiple teleport templates. Do not target another component's morph-managed contents unless that destination is protected with `live:ignore`. Prefer a stable destination outside Live roots. Teleport is a DOM-placement feature, not a modal library: dialogs still need accessible labeling, focus management, focus restoration, keyboard dismissal, and background interaction handling. Component-scoped CSS cannot reach content moved outside its physical scope; use explicit global classes for that content.

<a name="blade-example"></a>

## Blade example

```html
@model Details
<div>
    <button type="button" live:click="$toggle('Open')">Toggle details</button>
    <template live:teleport="body">
        <section live:cloak live:show="Open" aria-label="Details">
            <p>{{ Model.Title }}</p>
            <button type="button" live:click="$set('Open', false)">Close</button>
        </section>
    </template>
</div>
```

```csharp
public class Details : LiveComponent
{
    public bool Open { get; set; }
    public string Title { get; set; } = "Order details";
}
```

This is a plain region, not a complete modal dialog. For modal behavior use the UI Kit modal with its focus and keyboard handling.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
