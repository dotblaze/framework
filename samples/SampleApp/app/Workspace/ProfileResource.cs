using DotBlaze.Forms.Components;
using DotBlaze.Panel.Resources.RelationManagers;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;
using SampleApp.Panel.Resources.Posts.Schemas;
using SampleApp.Panel.Resources.Posts.Tables;

namespace SampleApp.Workspace;
using Schema = DotBlaze.Schemas.Schema;

public sealed class ProfileResource : DotBlaze.Panel.Resources.Resource<User>
{
    public override string Label => "Profile";
    public override bool IsScopedToTenant => false;
    public override Task<bool> CanView() => Task.FromResult(Auth.Check());
    public override Task<bool> CanCreate() => Task.FromResult(false);
    protected override Task<bool> CanViewRecord(User record) => Task.FromResult(record.Id.Equals(Auth.Id()));
    protected override Task<bool> CanEdit(User record) => CanViewRecord(record);
    public override Query<User> GetQuery() => User.Where(u => u.Id == (long)Auth.Id()!);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Name").Required().MaxLength(100));
    public override Table<User> Table(Table<User> table) => table.Columns(TextColumn.Make("Name"));
    public override IReadOnlyList<Type> GetRelations() => [typeof(PostsRelationManager)];
}

public sealed class PostsRelationManager : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Schema Form(Schema schema) => PostForm.Configure(schema);
    public override Table<Post> Table(Table<Post> table) => PostsTable.Configure(table);
}
