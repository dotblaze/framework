# File generation

- [Check the generated files](#check-the-generated-files)

Generate a panel provider once and a resource for each model you intend to manage.

When the packages are available in your configured NuGet source:

```sh
dotnet add package DotBlaze.Panel
dotblaze make:panel Admin
dotblaze make:panel-theme Acme
dotblaze make:panel-resource Product --generate --view
```

If you run commands through the project, use `dotnet run -- make:panel Admin` and `dotnet run -- make:panel-resource Product --generate --view` from the application root.

`make:panel-theme Acme` creates `wwwroot/css/panel/Acme.css` with light/dark tokens. Register it with `.Theme("~/css/panel/Acme.css")` in the provider; see [custom themes](panel-styling-overview.md#custom-themes). It does not rewrite the provider, and protects existing CSS unless `--force` is supplied.

The model must already exist and compile. `--generate` reads EF metadata without querying application records. It generates fields only for explicitly `[Fillable]` writable scalar properties, excluding primary keys, foreign keys, generated values, `[Hidden]`, and `[Guarded]` properties. Review the generated fields and configure trusted ownership separately. Without `--generate`, schema/table definitions are empty. `--view` adds a view page and infolist. Existing files are protected unless `--force` is passed; a conflict is detected before any file is written.

The generated structure follows the Filament 4 resource layout:

```text
app/
  Providers/Panel/AdminPanelProvider.cs
  Panel/Resources/Products/
    ProductResource.cs
    Schemas/
      ProductForm.cs
      ProductInfolist.cs
    Tables/
      ProductsTable.cs
    Pages/
      ListProducts.cs
      CreateProduct.cs
      EditProduct.cs
      ViewProduct.cs
```

Generated providers enable the panel login page and initially deny access. Configure the application's user model, choose the users who may enter, and define model policies before granting access.

An alternative item template is available:

```sh
dotnet new install DotBlaze.Templates
dotnet new dotblaze-panel -n YourAppNamespace -o app/Providers/Panel
```

This creates only `AdminPanelProvider.cs`. Use either the command or the item template for a given panel, not both.

<a name="check-the-generated-files"></a>

## Check the generated files

Set a panel access rule, register or discover the resource, and review the generated editable fields against the model’s policies. Compile the application before visiting its new route. See [getting started](panel-getting-started.md) for an end-to-end setup.
