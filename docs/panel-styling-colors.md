# Colors

Choose a primary palette for buttons and links, and semantic palettes for feedback.

```csharp
panel.Colors(new { primary = Color.Indigo, gray = Color.Zinc, danger = "#e11d48" });
```

Each color can be a palette from `DotBlaze.Support.Colors.Color` or any CSS color, from which shades 50 to 950 are
derived. Every color becomes the `--{color}-{shade}` variables and a `.fi-color-{color}` class. `PrimaryColor("#6366f1")`
still works.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>
