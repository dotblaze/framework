# Resources

A resource connects a model to a table, a form, an infolist and the URLs that display them. The product example below delegates each definition to its own class.

```csharp
using DotBlaze.Panel.Resources;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using Shop.Models;
using Shop.Panel.Resources.Products.Pages;
using Shop.Panel.Resources.Products.Schemas;
using Shop.Panel.Resources.Products.Tables;

namespace Shop.Panel.Resources.Products;
using Schema = DotBlaze.Schemas.Schema;

public sealed class ProductResource : Resource<Product>
{
    public override Schema Form(Schema schema) => ProductForm.Configure(schema);
    public override Table<Product> Table(Table<Product> table) => ProductsTable.Configure(table);
    public override Schema Infolist(Schema schema) => ProductInfolist.Configure(schema);

    public override IReadOnlyDictionary<string, PageRegistration> GetPages() =>
        new Dictionary<string, PageRegistration>
        {
            ["index"] = Page.Route<ListProducts>("/"),
            ["create"] = Page.Route<CreateProduct>("/create"),
            ["view"] = Page.Route<ViewProduct>("/{record}"),
            ["edit"] = Page.Route<EditProduct>("/{record}/edit")
        };
}
```

Schema configuration uses `Make()` and fluent field methods:

```csharp
public static Schema Configure(Schema schema) => schema.Components(
    Section.Make("Product details").Columns(2).Schema(
        TextInput.Make("Name").Required().MaxLength(120),
        TextInput.Make("Price").Numeric().MinValue(0).Required(),
        Toggle.Make("IsActive").Default(true),
        DatePicker.Make("AvailableOn")
    )
);
```

Use `DotBlaze.Forms.Components` and `DotBlaze.Schemas.Components` for fields and sections. Schema needs an explicit `DotBlaze.Schemas.Schema` alias where the core database `DotBlaze.Schema` would otherwise be selected.

```csharp
public static Table<Product> Configure(Table<Product> table) => table
    .Columns(
        TextColumn.Make("Name").Searchable().Sortable(),
        TextColumn.Make("Price").Sortable(),
        TextColumn.Make("IsActive").Badge()
    )
    .Filters(SelectFilter.Make("IsActive").Options(
        new Dictionary<string, string> { ["true"] = "Active", ["false"] = "Inactive" }))
    .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make())
    .ToolbarActions(BulkActionGroup.Make(DeleteBulkAction.Make()))
    .Paginated(25);
```

Import `DotBlaze.Tables`, `.Columns`, `.Filters`, and `DotBlaze.Actions`. Only developer-declared sortable columns and filter options are accepted from requests. Search, filtering, sorting and pagination run in the database. Search uses string `Contains`; case sensitivity follows the database/provider. Columns may read declared navigation paths such as `User.Name`; eager-load those relations in `GetQuery()` when needed. Editable fields target direct model properties; repeaters also support JSON strings and typed lists.

C# adaptations: resource methods use instance overrides rather than PHP static overrides; table model types are explicit (`Table<Product>`); page routes use `Page.Route<EditProduct>(...)`; custom action callbacks use `.Handle(...)`.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="List page: Search, filters, column manager and record actions.">
</picture>
