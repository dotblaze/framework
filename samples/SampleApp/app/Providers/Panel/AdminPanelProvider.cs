using DotBlaze.Panel;
using SampleApp.Models;
using SampleApp.Panel.Widgets;

namespace SampleApp.Providers.Panel;

public sealed class AdminPanelProvider : PanelProvider
{
    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("admin")
        .Path("admin")
        .BrandName("Sample workspace")
        .Access(_ => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null))
        .DiscoverResources(typeof(AdminPanelProvider).Assembly, "SampleApp.Panel.Resources")
        .Widgets(typeof(PostStats));
}
