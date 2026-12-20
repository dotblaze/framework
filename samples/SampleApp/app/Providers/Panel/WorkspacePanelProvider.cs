using DotBlaze.Panel;
using SampleApp.Models;
using SampleApp.Workspace;

namespace SampleApp.Providers.Panel;

public sealed class WorkspacePanelProvider : PanelProvider
{
    public override DotBlaze.Panel.Panel Panel(DotBlaze.Panel.Panel panel) => panel
        .Id("workspace")
        .Theme("~/css/studio.css")
        .Colors(new { primary = DotBlaze.Support.Colors.Color.Indigo })
        .Path("workspace").BrandName("Personal workspace")
        .Access(_ => Task.FromResult(Auth.Check()))
        .GlobalSearch()
        .Plugin(new DotBlaze.Panel.SavedFilters.SavedFiltersPlugin())
        .Tenant<User>(ownershipRelationship: "User")
        .Widgets(typeof(DotBlaze.Widgets.AccountWidget), typeof(DotBlaze.Widgets.PanelInfoWidget))
        .Plugin(new PublishingPlugin());
}
