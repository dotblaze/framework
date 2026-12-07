using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Posts.Tables;
using Action = DotBlaze.Actions.Action;

public static class PostsTable
{
    public static Table<Post> Configure(Table<Post> table) => table
        .Columns(
            TextColumn.Make("Title").Searchable().Sortable().Weight("medium"),
            TextColumn.Make("Body").Label("Excerpt").Limit(60).Color("gray").Toggleable(),
            IconColumn.Make("HasCover").Label("Cover").State(record => ((Post)record).CoverPath is not null).Boolean()
                .FalseIcon("heroicon-o-minus").FalseColor("gray").AlignCenter().Toggleable(),
            TextColumn.Make("Id").Label("ID").Sortable().Toggleable(),
            TextColumn.Make("CreatedAt").Label("Created").DateTime().Sortable().Toggleable()
        )
        .Filters(
            Filter.Make("WithCover").Label("With cover").Toggle().Query<Post>(query => query.Where(p => p.CoverPath != null))
        )
        .EmptyStateDescription("Create a post to get started.")
        .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make(), ActionGroup.Make(Replicate(), Retitle()))
        .ToolbarActions(DeleteBulkAction.Make(), ExportBulkAction.Make().Exporter<Exports.PostExporter>(),
            ImportAction.Make().Importer<Imports.PostImporter>(), ExportAction.Make().Exporter<Exports.PostExporter>());

    /// <summary>Copies a post (without its cover file) after asking for the copy's title, then opens the copy.</summary>
    public static ReplicateAction Replicate() => ReplicateAction.Make()
        .ExcludeAttributes("CoverPath")
        .Schema(TextInput.Make("Title").Label("Title of the copy").Required().MaxLength(255))
        .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title + " (copy)" })
        .ModalWidth("lg");

    /// <summary>A custom action with a form in a slide-over.</summary>
    public static Action Retitle() => Action.Make("retitle").Label("Change title").Icon("heroicon-m-pencil").Color("gray")
        .Schema(TextInput.Make("Title").Label("New title").Required().MaxLength(255))
        .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title })
        .SlideOver().ModalWidth("md").ModalDescription("Rename the post without opening the edit page.")
        .SuccessNotificationTitle("Title changed")
        .Authorize(record => Gate.Allows("update", record))
        .Action(async (record, data) => { var post = (Post)record!; post.Title = data["Title"]; await post.Save(); });
}
