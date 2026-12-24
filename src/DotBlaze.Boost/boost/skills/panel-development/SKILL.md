---
name: panel-development
description: Build and change the admin panel made with DotBlaze.Panel (the counterpart of Filament). Use it for resources, forms, tables, infolists, actions, widgets, and custom pages of a panel.
---

# Panel

- `dotblaze make:panel <Name>` creates a panel.
- `dotblaze make:panel-resource <Model> --generate --view` creates a resource with a form, table, and pages from the model's columns.

A form, in the resource's form class:

```csharp
public static Schema Configure(Schema schema) => schema.Components(
    Section.Make("Product details").Columns(2).Schema(
        TextInput.Make("Name").Required().MaxLength(120),
        Toggle.Make("IsActive").Default(true)
    )
);
```

A table, in its table class:

```csharp
public static Table<Product> Configure(Table<Product> table) => table
    .Columns(TextColumn.Make("Name").Searchable().Sortable())
    .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make())
    .Paginated(25);
```

## Rules

- `DotBlaze.Schema` (migrations) and `DotBlaze.Schemas.Schema` (panel) have the same name. A panel file needs an alias for the second one; generated files show it.
- Fields and columns are named after the model's properties.
- The model's policy decides what a user may see and do. Write the policy; do not only hide buttons.

Look up the options of a component with `search-docs`, for example `["panel select field relationship", "panel table filters"]`.
