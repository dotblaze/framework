# Modular architecture (DDD)

Keep model rules and application services in their domain module. A module can contribute panel resources through an `IPlugin` while the application provider controls which modules are installed.

```csharp
public sealed class PublishingPlugin : IPlugin
{
    public string GetId() => "publishing";
    public void Register(Panel panel) => panel.Resources(typeof(PostResource));
    public Task Boot(PanelContext context) => Task.CompletedTask;
}

panel.Plugin(new PublishingPlugin());
var plugin = panel.GetPlugin("publishing");
```

Import `DotBlaze.Panel.Contracts`. `Register` configures resources/widgets before DI registration and routing. `Boot` runs after panel access and tenant resolution, once per panel in each request. Plugin IDs must be unique within a panel. Plugin instances live with panel configuration; keep user/tenant state in the scoped context, not plugin instance fields.

Keep record queries and permissions in the resource, and call application services from its actions. This lets the same publishing workflow serve a panel editor and another application entry point.
