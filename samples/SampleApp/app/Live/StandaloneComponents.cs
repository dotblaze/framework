using DotBlaze.Components;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Schemas.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;
using ComponentAction = DotBlaze.Actions.Action;

namespace SampleApp.LiveComponents;

/// <summary>All six builders on an ordinary Live component, without a Panel or Resource.</summary>
public class StandaloneComponents : LiveComponent<StandaloneComponents>, IHasComponents
{
    public ComponentState Components { get; set; } = new();
    [Locked] public string Status { get; set; } = "";

    void IHasComponents.DefineComponents(ComponentHost host)
    {
        host.Form("post", Schema.Make().Components(
            Section.Make("Write a post").Schema(
                TextInput.Make("Title").Required().MaxLength(100),
                Textarea.Make("Body").Required().MinLength(5),
                FileUpload.Make("CoverPath").Label("Cover image").Image().MaxSize(1024).Disk("public").Directory("component-covers"))));
        host.Form("note", Schema.Make().Components(TextInput.Make("Note").MaxLength(100)));
        host.Schema("intro", Schema.Make().Components(
            Callout.Make("Standalone components").Info().Description("Schemas, forms, infolists, tables, actions and widgets in a normal Live component.")));
        host.Infolist("account", Schema.Make().Columns(2).Components(TextEntry.Make("Name"), TextEntry.Make("Email")),
            () => Task.FromResult<object?>(Auth.User<User>()));
        host.Table("posts", Table<Post>.Make().Columns(TextColumn.Make("Title").Searchable().Sortable(), TextColumn.Make("Body").Limit(60))
            .DefaultSort("Title").Paginated(5).Heading("Your posts")
            .RecordActions(ComponentAction.Make("rename").Label("Rename").Form(TextInput.Make("Title").Required().MaxLength(100))
                .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title })
                .Authorize(record => record is Post post && post.UserId == (long)Auth.Id()!)
                .Handle(async (record, data) => { var post = (Post)record!; await Gate.Authorize("update", post); post.Title = data["Title"]; await post.Save(); })),
            () => Post.Where(p => p.UserId == (long)Auth.Id()!), post => post.Id.ToString(), post => Gate.Allows("view", post));
        host.Action(ComponentAction.Make("clear-note").Label("Clear note").RequiresConfirmation()
            .Authorize(_ => Auth.Check()).Handle((_, _) => { Components.Forms["note"]["Note"] = ""; Status = "Note cleared."; return Task.CompletedTask; }));
        host.Widget("stats", new SampleApp.Panel.Widgets.PostStats());
        host.Widget("chart", new SampleApp.Panel.Widgets.PostsChart());
        host.Widget("media", new SampleApp.Panel.Widgets.SampleMedia());
        host.Infolist("media", Schema.Make().Components(MediaEntry.Make("Files").Label("Media infolist")),
            () => Task.FromResult<object?>(new { Files = SampleApp.Panel.Widgets.SampleMedia.Files }));
    }

    public async Task Save()
    {
        await Gate.Authorize("create", typeof(Post));
        await ComponentHost.For(this).SaveForm("post", async values =>
            await new Post { UserId = (long)Auth.Id()!, Title = values["Title"], Body = values["Body"], CoverPath = values.GetValueOrDefault("CoverPath") }.Save());
        await ComponentHost.For(this).Fill("post");
        Status = "Post created.";
    }
}
