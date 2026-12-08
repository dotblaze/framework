# Styling

- [Built-in themes](#built-in-themes)
  - [Default](#default)
  - [Noir](#noir)
  - [Sharp](#sharp)
  - [Soft](#soft)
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

### Default

The existing appearance: zinc grays, ring-bordered white surfaces and the primary color for active states. No extra preset CSS is loaded. See the [dashboard](#brand-and-content-width) screenshot below.

### Noir

Neutral black and white. The sidebar is light gray, cards are white with a visible outline, and the active navigation item is raised as an outlined card. Tabs sit in a gray tray with the active tab in white. Primary buttons, toggles and checkboxes use ink: black in light mode and white in dark mode.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/theme-noir-list-dark.png">
  <img src="images/panel/theme-noir-list.png" alt="Noir theme: products table with outlined cards and black primary button.">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/theme-noir-tabs-dark.png">
  <img src="images/panel/theme-noir-tabs.png" alt="Noir theme: form with a tab tray and outlined fields.">
</picture>

### Sharp

Square and technical. All corners are square, and surfaces are flat and outlined. Group labels, stat labels and table headers use uppercase with letter spacing. Stat values, end-aligned (numeric) columns and counts use a monospaced font. The active navigation item has an accent bar on the left. Tabs are underlined, table columns are ruled, and breadcrumbs are separated by `/`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/theme-sharp-list-dark.png">
  <img src="images/panel/theme-sharp-list.png" alt="Sharp theme: products table with ruled columns, uppercase headers and monospaced prices.">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/theme-sharp-tabs-dark.png">
  <img src="images/panel/theme-sharp-tabs.png" alt="Sharp theme: form with underlined tabs and square fields.">
</picture>

### Soft

Warm and rounded. Surfaces are cream, with a warm glow behind the page in dark mode. Navigation items, buttons, tabs and badges are pills. Fields are filled without borders, cards are gently lifted, and headings and the brand name use a serif font.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/theme-soft-list-dark.png">
  <img src="images/panel/theme-soft-list.png" alt="Soft theme: products table with cream surfaces, pill badges and filled fields.">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/theme-soft-tabs-dark.png">
  <img src="images/panel/theme-soft-tabs.png" alt="Soft theme: form with pill tabs and filled fields.">
</picture>

### Notes

All presets support light and dark modes on both panel and account pages. This is a provider-level selection, not a new end-user switcher; the existing light/dark/system switcher works independently. Selecting another preset replaces the previous one. Presets preserve your `.Colors(...)`, `.PrimaryColor(...)` and `.Font(...)` settings, except that Noir deliberately renders the primary color as neutral ink. Sharp works well with a blue primary, and Soft with a green primary and a warm gray:

```csharp
panel.Theme(PanelTheme.Soft).Colors(new { primary = Color.Emerald, gray = Color.Stone });
```

The screenshots use the sample app's indigo primary and zinc gray. Regenerate them with `npm run screenshots:panel -- --themes-only` from `tests/Browser`.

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

`~/` respects the application's path base. Custom stylesheets load after the preset and configured colors, in registration order. Edit the generated `:root` and `:root.dark` rules and use the [CSS hooks](panel-styling-css-hooks.md) for individual components. On a preset, `--fi-theme-radius`, `--fi-theme-control-radius` and `--fi-theme-badge-radius` control the corners of surfaces, controls and badges; `--fi-sidebar-bg`, `--fi-topbar-bg`, `--fi-surface-border`, `--fi-table-head-bg`, `--fi-input-bg` and `--fi-input-border` control the remaining fills and outlines. Serve the generated file through the application's normal static-file middleware.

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
