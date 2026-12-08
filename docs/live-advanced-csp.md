# Content Security Policy

Use the CSP runtime when your policy prohibits JavaScript `unsafe-eval`. Selecting that runtime does not create a complete site-wide CSP for your application.

- [Load the CSP variant](#load-the-csp-variant)
- [Keep expressions compatible](#keep-expressions-compatible)
- [Audit the whole page](#audit-the-whole-page)
- [Regression check](#regression-check)

<a name="load-the-csp-variant"></a>

## Load the CSP variant

Blade layout:

```html
{{ Live.Scripts(csp: true) }}
```

Blade layout:

```html
{{ Live.Scripts(csp: true) }}
```

ES module variant:

```html
{{ Live.Scripts(csp: true, esm: true) }}
```

Load exactly one variant per page and do not start a separate Alpine runtime. Importing the module elsewhere requires the same versioned URL emitted by the helper.

<a name="keep-expressions-compatible"></a>

## Keep expressions compatible

```html
<div x-data>
    <input live:model="Title" />
    <span live:text="Title"></span>
    <button type="button" live:click="Save">Save</button>
</div>
```

The CSP build uses Alpine’s CSP expression evaluator for directives/action arguments. Standard-build JavaScript expressions are not necessarily valid in CSP mode; test your actual expressions with the CSP runtime. Prefer simple property reads and named server actions.

<a name="audit-the-whole-page"></a>

## Audit the whole page

Account for all resources and inline scripts/styles produced by the layout, components and third-party libraries. `Live.Scripts()` includes inline styling for cloaking; component `Styles` produces style blocks. A policy allowing the runtime script does not automatically permit those styles. Configure the site’s headers deliberately, inspect browser violations, and test navigation as well as initial load. Do not add `unsafe-eval` just to silence an incompatible expression.

<a name="regression-check"></a>

## Regression check

```sh
node tests/Browser/live.bundles.js
```

The bundle smoke test covers the shipped runtime variants. It is not proof that your complete application complies with your production policy.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
