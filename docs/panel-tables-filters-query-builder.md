# Query builder

Expose a small set of allowed conditions when readers need to combine several rules.

```csharp
QueryBuilder.Make().Constraints(
    TextConstraint.Make("Name"),
    NumberConstraint.Make("Price"),
    DateConstraint.Make("PublishedAt").Label("Published at"),
    BooleanConstraint.Make("IsFeatured"),
    SelectConstraint.Make("Category").Options(Product.Categories)
).ColumnSpanFull();
```

Users add rules (all rules of a group must match) and OR groups. Only the declared constraints and their operators are
accepted, and values are passed to the database as parameters. The query builder needs a live table.

[View ProductsTable.cs in SampleApp](https://github.com/dotblaze/framework/blob/1.x/samples/SampleApp/app/Panel/Resources/Showcase/Tables/ProductsTable.cs)
