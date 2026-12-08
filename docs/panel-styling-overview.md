# Styling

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
