# Styles

Style Live components using global classes or scoped component CSS. Live itself does not supply a visual design system.

- [Usage](#usage)

<a name="usage"></a>

## Usage

Override `Styles` with CSS. DotBlaze inserts a style block inside the component root, wrapped in a native CSS `@scope` tied to this component instance's `live:id`.

```csharp
public override string Styles => """
    :scope { border: 1px solid #888; padding: 1rem; }
    .heading { font-weight: bold; }
    button:hover { text-decoration: underline; }
    @media (prefers-reduced-motion: no-preference) {
        button { transition: opacity 150ms; }
    }
    """;
```

Use `:scope` for the component root. Ordinary selectors target its descendants and stop at nested Live component roots. Two component instances have separate scopes, and replacing/removing the root also removes its style block. Normal CSS inheritance still applies: inherited color or font values can reach children. This is selector scoping, not Shadow DOM or a security sandbox; CSS names such as keyframes are not automatically renamed. Supply developer-authored CSS only, not user input.

Native CSS `@scope` support is required; unsupported browsers ignore the scoped rules. Keep global styles in your regular stylesheet. Teleported content is physically outside the component root, so these scoped selectors do not reach it: give teleported content explicit classes and style those in the page stylesheet.

[Live overview and installation](live.md#installation) · [Security](live.md#action-security)
