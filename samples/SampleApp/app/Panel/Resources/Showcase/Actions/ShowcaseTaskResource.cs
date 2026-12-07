using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Infolists.Components;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using DotBlaze.Schemas;
using SampleApp.Models;
using SampleApp.Panel.Exports;

namespace SampleApp.Panel.Resources.Showcase.Actions;
using Action = DotBlaze.Actions.Action;
using Schema = DotBlaze.Schemas.Schema;

/// <summary>
/// The actions showcase: a "simple" resource managed in modals (create / view / edit slide-over), soft deletes with
/// restore and force delete, an action group per row, a custom action with a form, and grouped bulk actions.
/// </summary>
public sealed class ShowcaseTaskResource : DotBlaze.Panel.Resources.Resource<ShowcaseTask>
{
    static readonly Dictionary<string, string> Statuses = new() { ["todo"] = "To do", ["doing"] = "Doing", ["done"] = "Done" };
    public override string Label => "Tasks";
    public override string NavigationGroup => "Showcase";
    public override Schema Form(Schema schema) => schema.Columns(2).Components(
        TextInput.Make("Title").Required().MaxLength(255),
        Select.Make("Status").Required().Options(Statuses).Default("todo"),
        Textarea.Make("Notes").MaxLength(2000).ColumnSpanFull()
    );
    public override Schema Infolist(Schema schema) => schema.Columns(2).Components(
        TextEntry.Make("Title"), TextEntry.Make("Status").Badge(), TextEntry.Make("Notes"), TextEntry.Make("CreatedAt").Label("Created")
    );
    public override Table<ShowcaseTask> Table(Table<ShowcaseTask> table) => table
        .Columns(TextColumn.Make("Title").Searchable().Sortable(), TextColumn.Make("Status").Badge(), TextColumn.Make("DeletedAt").Label("Deleted").DateTime())
        .Filters(TrashedFilter.Make(), SelectFilter.Make("Status").Options(Statuses))
        .RecordActions(
            ViewAction.Make().Modal(),
            EditAction.Make().Modal().SlideOver(),
            ActionGroup.Make(
                Action.Make("set-status").Label("Change status").Icon("heroicon-m-arrow-path").Color("warning")
                    .Schema(Select.Make("Status").Required().Options(Statuses))
                    .FillForm(record => new Dictionary<string, string> { ["Status"] = ((ShowcaseTask)record!).Status })
                    .ModalHeading("Change the status").ModalDescription("The new status is saved right away.").ModalWidth("md")
                    .ModalSubmitActionLabel("Save status").SuccessNotificationTitle("Status changed")
                    .Authorize(record => record is ShowcaseTask task && task.DeletedAt is null && task.UserId == (long)Auth.Id()!)
                    .Action(async (record, data) => { var task = (ShowcaseTask)record!; task.Status = data["Status"]; await task.Save(); }),
                ReplicateAction.Make().ExcludeAttributes("DeletedAt").RedirectToReplica(false)
                    .BeforeReplicaSaved((replica, _) => ((ShowcaseTask)replica).Title += " (copy)"),
                DeleteAction.Make(),
                RestoreAction.Make(),
                ForceDeleteAction.Make()))
        .ToolbarActions(BulkActionGroup.Make(
            BulkAction.Make("mark-done").Label("Mark as done").Icon("heroicon-m-check-circle").Color("success").RequiresConfirmation()
                .Authorize(record => record is ShowcaseTask { DeletedAt: null })
                .Action(async records => { foreach (ShowcaseTask task in records) { task.Status = "done"; await task.Save(); } })
                .SuccessNotificationTitle("Marked as done"),
            ExportBulkAction.Make().Exporter<ShowcaseTaskExporter>(),
            DeleteBulkAction.Make(),
            RestoreBulkAction.Make(),
            ForceDeleteBulkAction.Make()));
    public override Query<ShowcaseTask> GetQuery() => ShowcaseTask.Where(task => task.UserId == (long)Auth.Id()!);
    protected override ShowcaseTask NewModel() => new() { UserId = (long)Auth.Id()! };
    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<bool> CanCreate() => CanView();
    protected override Task<bool> CanViewRecord(ShowcaseTask record) => Task.FromResult(record.UserId == (long)Auth.Id()!);
    protected override Task<bool> CanEdit(ShowcaseTask record) => CanViewRecord(record);
    protected override Task<bool> CanDelete(ShowcaseTask record) => CanViewRecord(record);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ManageShowcaseTasks>("/")
    };
}

/// <summary>A "manage records" page: everything happens in modals.</summary>
public sealed class ManageShowcaseTasks : ListRecords<ShowcaseTaskResource>
{
    public override IReadOnlyList<Action> GetHeaderActions() =>
    [
        ActionGroup.Make(
            Action.Make("docs").Label("Actions documentation").Icon("heroicon-m-book-open").Url("https://filamentphp.com/docs/actions", openInNewTab: true)
        ).Label("More").Tooltip("More"),
        CreateAction.Make().Modal().Label("New task").KeyBindings("mod+k")
    ];
}
