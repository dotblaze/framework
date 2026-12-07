using DotBlaze.Actions;
using DotBlaze.Panel.Resources.Pages;

namespace SampleApp.Panel.Resources.Posts.Pages;

public sealed class ViewPost : ViewRecord<PostResource>
{
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
        [EditAction.Make(), ActionGroup.Make(Tables.PostsTable.Replicate(), DeleteAction.Make())];
}
