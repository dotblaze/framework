# Getting started

- [Generate the panel and resource](#generate-the-panel-and-resource)
- [Register and open the panel](#register-and-open-the-panel)

Build an admin panel for an existing model, grant a user access, and open the first resource.

<a name="generate-the-panel-and-resource"></a>

## Generate the panel and resource

When the packages are available in your configured NuGet source:

```sh
dotnet add package DotBlaze.Panel
dotblaze make:panel Admin
dotblaze make:panel-resource Product --generate --view
```

If you run commands through the project, use `dotnet run -- make:panel Admin` and `dotnet run -- make:panel-resource Product --generate --view` from the application root.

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

<a name="register-and-open-the-panel"></a>

## Register and open the panel

```csharp
using DotBlaze.Panel;

namespace Shop.Providers.Panel;

public sealed class AdminPanelProvider : PanelProvider
{
    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("admin")
        .Path("admin")
        .Login()
        .BrandName("Shop administration")
        .Access(_ => DotBlaze.Gate.Allows("viewPanel"))
        .DiscoverResources(typeof(AdminPanelProvider).Assembly, "Shop.Panel.Resources");
}
```

DotBlaze discovers the provider in the application assembly. Define the access rule in your application provider’s `Boot` method. For example, for a user model with a server-managed `IsAdmin` flag:

```csharp
Gate.Define<User>("viewPanel", user => user.IsAdmin);
```

See [authorization](authorization.md) to define the resource model’s view and write policies. Resource discovery is limited to the supplied assembly and namespace; it does not turn every model into a resource. Explicit registration is also available with `.Resources(typeof(ProductResource))`.

Register another provider with a unique `.Id()` and non-overlapping `.Path()` for a second panel. Each panel has its own access callback, resources, widgets and `.Middleware(...)`.

Run `dotblaze migrate` to apply your application migrations. Start the application with `dotblaze serve` and open `/admin/login`. Sign in with a user allowed by `viewPanel`. Open Products to see the list. To try an already configured example, run SampleApp, register and verify your email, and visit `/admin/posts`. Continue with [Resources](panel-resources-overview.md) to configure the fields and actions.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/list-dark.png">
  <img src="images/panel/list.png" alt="List page: Search, filters, column manager and record actions.">
</picture>
