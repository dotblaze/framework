using DotBlaze.Actions;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using DotBlaze.Tables.Filters;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Posts.Tables;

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
        .RecordActions(ViewAction.Make(), EditAction.Make(), DeleteAction.Make())
        .ToolbarActions(DeleteBulkAction.Make(), ImportAction.Make().Importer<Imports.PostImporter>(), ExportAction.Make().Exporter<Exports.PostExporter>());
}
