# Teleport

Place markup elsewhere in the document without changing which component owns its state and actions.

- [Usage](#usage)

<a name="usage"></a>

## Usage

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

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
