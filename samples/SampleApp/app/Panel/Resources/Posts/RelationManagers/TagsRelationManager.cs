using DotBlaze.Forms.Components;
using DotBlaze.Panel.Resources.RelationManagers;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;

namespace SampleApp.Panel.Resources.Posts.RelationManagers;
using Schema = DotBlaze.Schemas.Schema;

public sealed class TagsRelationManager : RelationManager<Post, Tag>
{
    public override string Relationship => "Tags";
    public override bool CanAttachRecords => true;
    public override string RecordTitleAttribute => "Name";
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Name").Required().MaxLength(100));
    public override Table<Tag> Table(Table<Tag> table) => table.Columns(TextColumn.Make("Name").Searchable().Sortable());
    protected override Tag NewModel() => new() { UserId = OwnerRecord.UserId };
    protected override Query<Tag> GetAttachableQuery() => Tag.Where(t => t.UserId == OwnerRecord.UserId);
}
