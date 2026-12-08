# Empty state

Tell readers why the list is empty and give them an appropriate first action.

```csharp
table.EmptyStateHeading("No products yet")
    .EmptyStateDescription("Create your first product.")
    .EmptyStateIcon("heroicon-o-shopping-bag")
    .EmptyStateActions(CreateAction.Make(),
        Action.Make("seed").Label("Seed demo data").Handle((_, _) => DemoSeeder.Seed()));
```

Without a heading the empty state reads "No records found". Custom actions run only when `Authorize(...)` allows them, or
when the user can create records.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/tables-empty-dark.png">
  <img src="images/panel/tables-empty.png" alt="The empty state with a call to action">
</picture>

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
