using DotBlaze.Actions;
using DotBlaze.Panel.Resources.Pages;

namespace SampleApp.Panel.Resources.Posts.Pages;

public sealed class EditPost : EditRecord<PostResource>
{
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
        [ViewAction.Make(), Tables.PostsTable.Replicate(), DeleteAction.Make()];
}
