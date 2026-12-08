# Panel configuration

- [Configure presentation](#configure-presentation)

Define the URL, login behavior, access rule and resource discovery in a panel provider.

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

Define `viewPanel` in the application. Resource discovery is limited to the supplied assembly and namespace; it does not turn every model into a resource. Explicit registration is also available with `.Resources(typeof(ProductResource))`.

Register another provider with a unique `.Id()` and non-overlapping `.Path()` for a second panel. Each panel has its own access callback, resources, widgets and `.Middleware(...)`.

<a name="configure-presentation"></a>

## Configure presentation

```csharp
panel.BrandName("Acme").BrandLogo("/img/logo.svg").DarkModeBrandLogo("/img/logo-dark.svg").BrandLogoHeight("2rem")
     .Favicon("/favicon.png")
     .MaxContentWidth("full");       // xs … 7xl (default), full, screen-sm … screen-2xl or screen
```

See [registering assets](panel-advanced-registering-assets.md) to configure a stylesheet or select the ESM bundle.

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/dashboard-dark.png">
  <img src="images/panel/dashboard.png" alt="Dashboard: Stats, charts and a custom widget.">
</picture>
