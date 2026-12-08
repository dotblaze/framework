using DotBlaze.Components;
using DotBlaze.Forms.Components;
using DotBlaze.Schemas;
using DotBlaze.Schemas.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Columns.Summarizers;
using DotBlaze.Tables.Filters;
using DotBlaze.Tables.Grouping;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;
using ComponentAction = DotBlaze.Actions.Action;

namespace SampleApp.LiveComponents;

public class StandaloneAdvanced : LiveComponent, IHasComponents
{
    public ComponentState Components { get; set; } = new();
    [Locked] public string Status { get; set; } = "";

    void IHasComponents.DefineComponents(ComponentHost host)
    {
        host.Widget("clock", new StandaloneClockWidget());
        host.Form("wizard", Schema.Make().Components(Wizard.Make(
            Step.Make("Details").Schema(TextInput.Make("Subject").Required()),
            Step.Make("Review").Schema(Textarea.Make("Message").Required())).Key("compose").SubmitAction("Validate wizard")));
        host.Action(ComponentAction.Make("attachment-note").Label("Attachment and checklist").Form(
            TextInput.Make("Title").Required(),
            FileUpload.Make("Attachment").MaxSize(64).Disk("local").Directory("standalone-attachments"),
            Repeater.Make("Checklist").Schema(TextInput.Make("Task").Required()).Cloneable())
            .Authorize(_ => Auth.Check()).Handle((_, values) => { Status = "Validated modal: " + values["Title"]; return Task.CompletedTask; }));
        host.Table("advanced", Table<Post>.Make().Columns(
                TextColumn.Make("Id").Sortable().Summarize(Count.Make()),
                TextInputColumn.Make("Title").Rules("required", "max:100").Searchable(isIndividual: true).Sortable(),
                TextColumn.Make("Body").Limit(50).Toggleable())
            .Groups(Group.Make("CreatedAt").Date()).DefaultGroup("CreatedAt").DefaultSort("Title").Paginated(5)
            .Filters(SelectFilter.Make("Title").Multiple().Options(new Dictionary<string, string> { ["Example"] = "Example", ["Draft"] = "Draft" }),
                QueryBuilder.Make("rules").Constraints(TextConstraint.Make("Title")))
            .DeferFilters().Heading("Grouped posts with summaries"),
            () => Post.Where(p => p.UserId == (long)Auth.Id()!), p => p.Id.ToString(), p => Gate.Allows("view", p), p => Gate.Allows("update", p));
        host.Table("cards", Table<Post>.Make().Columns(DotBlaze.Tables.Columns.Layout.Stack.Make(
                TextColumn.Make("Title").Weight("semibold"), TextColumn.Make("Body").Limit(80)))
            .ContentGrid(1, md: 2).Paginated(5).Heading("Post cards"),
            () => Post.Where(p => p.UserId == (long)Auth.Id()!), p => p.Id.ToString(), p => Gate.Allows("view", p));
    }
    public async Task Save()
    {
        await ComponentHost.For(this).GetState("wizard");
        Status = "Wizard validated.";
    }
}
