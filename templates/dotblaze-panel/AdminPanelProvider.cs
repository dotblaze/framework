using DotBlaze.Panel;

namespace PanelApp.Providers.Panel;

public sealed class AdminPanelProvider : PanelProvider
{
    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("admin")
        .Path("admin")
        .Login()
        .BrandName("Control panel")
        .Access(_ => Task.FromResult(false))
        .DiscoverResources(typeof(AdminPanelProvider).Assembly, "PanelApp.Panel.Resources");
}
