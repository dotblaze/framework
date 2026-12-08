# Stats overview widgets

Show totals or short trends as cards. Query the records the current user is allowed to see.

```csharp
public sealed class PostStats : StatsOverviewWidget
{
    public override async Task<IReadOnlyList<Stat>> GetStats() =>
    [
        Stat.Make("Posts", await Post.Count()).Description("3 this week").DescriptionIcon("heroicon-m-arrow-trending-up")
            .Color("success").Chart(1, 3, 2, 5, 4),
        Stat.Make("Drafts", 2).Url("/admin/posts"),
    ];
}
```

The number of cards per row is 3 or 4, picked from the number of stats as Filament does. Override `Columns` to fix it.
`ExtraAttributes(...)` adds attributes to a card. Event handler (`on*`) attributes are rejected.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>
