using DotBlaze.Panel;
using DotBlaze.Panel.Contracts;

namespace SampleApp.Workspace;

public sealed class PublishingPlugin : IPlugin
{
    public string GetId() => "publishing";
    public void Register(DotBlaze.Panel.Panel panel) => panel.Resources(typeof(WorkspacePostResource), typeof(ProfileResource));
    public Task Boot(PanelContext context) => Task.CompletedTask;
}
