# Panel actions

Actions are the buttons, links and menu items of the panel: page header actions, table row actions and bulk actions.
An action can open a URL or page, ask for confirmation, show a form (or any view) in a modal or slide-over, and run a
handler. The API follows Filament v5; every action is re-resolved by name from your definitions and re-authorized on the
server for each request, so the browser can only run actions you defined, on records it is allowed to see.

```csharp
using DotBlaze.Actions;
using Action = DotBlaze.Actions.Action; // System.Action has the same name
```

## Custom actions

```csharp
Action.Make("publish")
    .Label("Publish").Icon("heroicon-m-check").Color("success")
    .RequiresConfirmation()
    .Authorize(record => Gate.Allows("update", record))
    .Action(async record => { var post = (Post)record!; post.PublishedAt = DateTime.UtcNow; await post.Save(); })
    .SuccessNotificationTitle("Published");
```

Custom actions are **denied unless authorized** with `.Authorize(...)` (a closure, a `bool`, or an async policy check).
URL actions without `Authorize` are allowed. `.Action(...)` is Filament's `->action()`; `.Handle(...)` is the same.

## Trigger styles

```csharp
Action.Make("preview").Link();                    // default in table rows
Action.Make("preview").Button();                  // default in headers and the bulk toolbar
Action.Make("preview").IconButton().Icon("heroicon-m-eye").Tooltip("Preview");
Action.Make("preview").Badge().Color("info");
Action.Make("preview").Icon("heroicon-m-arrow-right", position: "after").Size("lg").Outlined();
Action.Make("preview").LabeledFrom("md");         // icon button on small screens
Action.Make("inbox").CountBadge("3", "danger");
Action.Make("save").KeyBindings("mod+s");
Action.Make("docs").Url(record => $"/docs/{((Post)record!).Id}", openInNewTab: true);
Action.Make("archive").Visible(record => ((Post)record!).ArchivedAt is null);
Action.Make("archive").ExtraAttributes(new Dictionary<string, string> { ["data-test"] = "archive" });
```

Colors are panel palettes (`primary`, `gray`, `danger`, `success`, `warning`, `info` or your own); the trigger gets
`.fi-color-{name}`. `ExtraAttributes` rejects event handlers (`on*`), `href`, `style`, `class` and `type`.

## Modals

A form modal (the data is validated with the fields' rules before the handler runs):

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-create-modal-dark.png">
  <img src="images/panel/actions-create-modal.png" alt="A create action in a modal">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/slide-over-dark.png">
  <img src="images/panel/slide-over.png" alt="A slide-over action with a form">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-view-modal-dark.png">
  <img src="images/panel/actions-view-modal.png" alt="A view modal">
</picture>

```csharp
Action.Make("retitle")
    .Schema(TextInput.Make("Title").Required().MaxLength(255))
    .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title })
    .Action(async (record, data) => { var post = (Post)record!; post.Title = data["Title"]; await post.Save(); });
```

Modal options:

```csharp
.ModalHeading("Change the title").ModalDescription("The old title is kept in the history.")
.ModalIcon("heroicon-o-pencil", "warning")
.ModalWidth("lg")                    // xs, sm, md, lg, xl, 2xl … 7xl, screen (default: md for confirmations, 4xl for forms)
.SlideOver()                         // full-height panel from the right
.ModalSubmitActionLabel("Save").ModalCancelActionLabel("Close")
.ModalFooterActionsAlignment("end")  // start (forms), center (confirmations), end
.CloseModalByClickingAway(false)
.ModalContent("/Views/Posts/Preview.cshtml")       // model: ActionModalView (Action, Record, Component, Page)
.ModalContentFooter("/Views/Posts/Hint.cshtml")
.ModalSubmitAction(false)                          // only a cancel button
.ModalHidden()                                     // run right away
```

Confirmation modals show the icon in a colored circle, the heading ("Delete post") and "Are you sure you would like to do
this?", with **Cancel** and **Confirm** buttons. Modals are `<dialog>` elements labelled by their heading: focus stays inside,
Esc closes them, and clicking the backdrop closes them unless disabled.

## Grouping actions

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/action-group-dark.png">
  <img src="images/panel/action-group.png" alt="An action group dropdown on a row">
</picture>

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-row-menu-dark.png">
  <img src="images/panel/actions-row-menu.png" alt="A grouped row menu with a destructive action">
</picture>

```csharp
table.RecordActions(
    ViewAction.Make(), EditAction.Make(),
    ActionGroup.Make(ReplicateAction.Make(), DeleteAction.Make()));   // ellipsis-vertical dropdown

ActionGroup.Make(...).Label("More").Button().Icon("heroicon-m-chevron-down", "after").DropdownPlacement("bottom-start");
```

Groups work in table rows and in page headers. Items are authorized one by one; a group with no allowed items is hidden.
The dropdown is keyboard accessible (arrow keys, Esc) and positioned so table scrolling does not clip it.

## Bulk actions

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/actions-bulk-dark.png">
  <img src="images/panel/actions-bulk.png" alt="Bulk selection with a bulk action bar">
</picture>

```csharp
table.ToolbarActions(BulkActionGroup.Make(
    BulkAction.Make("mark-done").RequiresConfirmation()
        .Authorize(record => ((Task)record!).DeletedAt is null)   // checked for every selected record
        .Action(async records => { foreach (Task task in records) { task.Done = true; await task.Save(); } }),
    ExportBulkAction.Make().Exporter<TaskExporter>(),
    DeleteBulkAction.Make(), RestoreBulkAction.Make(), ForceDeleteBulkAction.Make()));
```

A `BulkActionGroup` renders as a "Bulk actions" dropdown; ungrouped bulk actions render as buttons. The toolbar appears
while records are selected and shows "N records selected" with **Select all** (this page) and **Deselect all**. Selected ids
are found in the resource's scoped query (other users' or tenants' ids are "not found"), each record is authorized, and the
whole action runs in one transaction. Records an action does not apply to (restoring a record that is not trashed) are skipped.
Selection checkboxes are shown by the table when it has bulk actions.

## Prebuilt actions

<picture>
  <source media="(prefers-color-scheme: dark)" srcset="images/panel/delete-modal-dark.png">
  <img src="images/panel/delete-modal.png" alt="The delete confirmation modal">
</picture>

| Action | Does | Policy |
| --- | --- | --- |
| `CreateAction` | create page link, or `.Modal()` with the resource form (`.CreateAnother(false)` hides "Create & create another") | `CanCreate` |
| `ViewAction` | view page link, or `.Modal()` with the infolist | `CanViewRecord` |
| `EditAction` | edit page link, or `.Modal()` with the resource form (combine with `.SlideOver()`) | `CanEdit` |
| `DeleteAction` / `DeleteBulkAction` | confirm, then delete (soft delete for `ISoftDeletes` models) | `CanDelete` |
| `ReplicateAction` | copy the record (not the key or timestamps), optional form, open the copy's edit page | `CanReplicate` (create + view) |
| `ForceDeleteAction` / `ForceDeleteBulkAction` | delete for good (trashed records of soft-deleting models) | `CanForceDelete` (defaults to delete) |
| `RestoreAction` / `RestoreBulkAction` | restore trashed records | `CanRestore` (defaults to delete) |
| `ImportAction` | CSV upload, column mapping preview, optional queue | `CanCreate` |
| `ExportAction` / `ExportBulkAction` | CSV or XLSX of the filtered table / the selection | `CanView` / `CanViewRecord` |

`.Authorize(...)` on a prebuilt action narrows its policy. Modal create/edit forms cover the resource's plain fields; file
uploads and relationship repeaters keep their stored values (use the create and edit pages for those).

```csharp
ReplicateAction.Make()
    .ExcludeAttributes("Slug", "PublishedAt")
    .Schema(TextInput.Make("Title").Required())
    .FillForm(record => new Dictionary<string, string> { ["Title"] = ((Post)record!).Title + " (copy)" })
    .BeforeReplicaSaved((replica, data) => ((Post)replica).Title = data["Title"])   // default: form fields copied onto properties
    .AfterReplicaSaved(async (replica, original) => { /* copy relations */ })
    .RedirectToReplica(false);                                                      // or .SuccessRedirectUrl(replica => ...)
```

Notifications use Filament's titles ("Deleted", "Restored", "Replicated", "Created", "Saved"); custom actions show
`.SuccessNotificationTitle(...)` (and `.SuccessNotificationBody`); database errors show `.FailureNotificationTitle(...)`.

## Header actions

```csharp
public sealed class EditPost : EditRecord<PostResource>
{
    public override IReadOnlyList<Action> GetHeaderActions() => [ViewAction.Make(), ReplicateAction.Make(), DeleteAction.Make()];
}
public sealed class ViewPost : ViewRecord<PostResource>
{
    public override IReadOnlyList<Action> GetHeaderActions() => [EditAction.Make(), ActionGroup.Make(DeleteAction.Make())];
}
```

On edit and view pages header actions run on the page's record; deleting it returns to the list. List pages default to
`CreateAction`, edit pages to `DeleteAction`. Import and export actions placed in the table toolbar also show in the header.

## Soft deletes

Implement `ISoftDeletes` (a `DeletedAt` column, `t.SoftDeletes()` in the migration) and add the trashed filter:

```csharp
table.Filters(TrashedFilter.Make())   // Without (default) / With / Only trashed records
     .RecordActions(EditAction.Make(), DeleteAction.Make(), RestoreAction.Make(), ForceDeleteAction.Make())
     .ToolbarActions(BulkActionGroup.Make(DeleteBulkAction.Make(), RestoreBulkAction.Make(), ForceDeleteBulkAction.Make()));
```

Delete shows on records that are not trashed; restore and force delete only on trashed ones (force delete on every record
of models without soft deletes). Trashed rows offer no view/edit actions, since the resource's pages load records without
trashed ones. See `samples/SampleApp/app/Panel/Resources/Showcase/Actions` for a complete "manage records" resource.

## Import and export

```csharp
table.ToolbarActions(
    ImportAction.Make().Importer<PostImporter>().MaxRows(5000).Queued(),
    ExportAction.Make().Exporter<PostExporter>());
```

The import modal takes a CSV file, previews its columns (**Preview columns**) and maps them to the importer's columns;
failed rows are returned as a CSV report. Exports offer the exporter's columns and a **Format** (CSV or XLSX). Queued
transfers write their result for the user to download with "Check transfer result".
