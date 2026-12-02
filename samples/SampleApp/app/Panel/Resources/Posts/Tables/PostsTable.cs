using DotBlaze.Actions;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Posts.Tables;

public static class PostsTable
{
    public static Table<Post> Configure(Table<Post> table) => table
        .Columns(
            TextColumn.Make("Title").Searchable().Sortable(),
            TextColumn.Make("Id").Label("ID").Sortable(),
            TextColumn.Make("CreatedAt").Label("Created").DateTime().Sortable()
        )
        .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make())
        .ToolbarActions(DeleteBulkAction.Make(), ImportAction.Make().Importer<Imports.PostImporter>(), ExportAction.Make().Exporter<Exports.PostExporter>());
}
