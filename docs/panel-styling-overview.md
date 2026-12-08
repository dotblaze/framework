# Styling

- [Built-in themes](#built-in-themes)
- [Custom themes](#custom-themes)
- [Brand and content width](#brand-and-content-width)

Configure the panel’s theme, font, brand assets and content width in the provider. The theme setting applies to the shell and resource pages.

```csharp
panel.DarkMode()                     // adds the theme switcher; the choice is stored in localStorage["theme"]
     .DefaultThemeMode("system")     // "light", "dark" or "system"
     .Theme("/css/admin-theme.css")  // an extra stylesheet loaded after the panel's
     .Font("Inter");
```

Dark mode puts the `dark` class on `<html>`. Write dark rules as `:where(.dark) .my-class { ... }` so they do not out-rank
your light rules. The surface variables (`--fi-body-bg`, `--fi-surface`, `--fi-surface-hover`, `--fi-text`,
`--fi-text-muted`, `--fi-divider`) already switch with the theme.

## Built-in themes

Select the panel's style in its provider:

```csharp
using DotBlaze.Panel;

panel.Theme(PanelTheme.Noir); // Default, Noir, Sharp or Soft
```

- **Default** keeps the existing appearance and loads no additional preset CSS.
- **Noir** uses neutral surfaces, restrained corners and contrasting active navigation.
- **Sharp** uses square corners, defined borders and flat surfaces.
- **Soft** uses rounded corners, gentle shadows and softly tinted surfaces.

All presets support light and dark modes on both panel and account pages. This is a provider-level selection, not a new end-user switcher; the existing light/dark/system switcher works independently. Selecting another preset replaces the previous one. Presets preserve your `.Colors(...)`, `.PrimaryColor(...)` and `.Font(...)` settings, so branding can differ from the reference images.

## Custom themes

Generate a plain CSS file; no frontend build step is needed:

```sh
dotblaze make:panel-theme Acme
# Or: dotnet run -- make:panel-theme Acme
```

This creates `wwwroot/css/panel/Acme.css`, containing editable light and dark surface tokens. Names must be simple identifiers (letters, digits and underscores, not starting with a digit). Existing files are not overwritten unless `--force` is supplied.

Register the generated file in your panel provider:

```csharp
panel.Theme("~/css/panel/Acme.css");
// Or customize a built-in base:
panel.Theme(PanelTheme.Soft).Theme("~/css/panel/Acme.css");
```

`~/` respects the application's path base. Custom stylesheets load after the preset and configured colors, in registration order. Edit the generated `:root` and `:root.dark` rules and use the [CSS hooks](panel-styling-css-hooks.md) for individual components. On a preset, `--fi-theme-radius` and `--fi-theme-control-radius` control the main surface and control corners. Serve the generated file through the application's normal static-file middleware.

<a name="brand-and-content-width"></a>

## Brand and content width

```csharp
panel.BrandName("Acme").BrandLogo("/img/logo.svg").DarkModeBrandLogo("/img/logo-dark.svg").BrandLogoHeight("2rem")
     .Favicon("/favicon.png")
     .MaxContentWidth("full");       // xs … 7xl (default), full, screen-sm … screen-2xl or screen
```

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>
