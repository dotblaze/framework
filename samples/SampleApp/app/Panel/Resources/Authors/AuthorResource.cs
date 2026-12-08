using DotBlaze.Actions;
using DotBlaze.Forms.Components;
using DotBlaze.Panel;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Panel.Resources.RelationManagers;
using DotBlaze.Tables;
using DotBlaze.Tables.Columns;
using SampleApp.Models;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Panel.Resources.Authors;

/// <summary>Nested resource example using the existing User → Posts relationship.</summary>
public sealed class AuthorResource : DotBlaze.Panel.Resources.Resource<User>
{
    public override string Slug => "authors";
    public override string Label => "Authors";
    public override string NavigationGroup => "Nested resources";
    public override bool IsScopedToTenant => false;
    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<bool> CanCreate() => Task.FromResult(false);
    protected override Task<bool> CanViewRecord(User record) => Task.FromResult(record.Id.Equals(Auth.Id()));
    protected override Task<bool> CanEdit(User record) => CanViewRecord(record);
    public override Query<User> GetQuery() => User.Where(user => user.Id == (long)Auth.Id()!);
    public override Schema Form(Schema schema) => schema.Components(TextInput.Make("Name").Required().MaxLength(100));
    public override Table<User> Table(Table<User> table) => table.Columns(TextColumn.Make("Name"))
        .RecordActions(EditAction.Make(), DotBlaze.Actions.Action.Make("posts").Label("Manage posts")
            .Url(record => PanelContext.Current.Panel!.Root + "/authors/" + ((User)record!).Id + "/posts"));
    public override IReadOnlyDictionary<string, Type> GetRelationManagers() => new Dictionary<string, Type> { ["Posts"] = typeof(AuthorPostsRelationManager) };
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListRecords<AuthorResource>>("/"),
        ["edit"] = Page.Route<EditRecord<AuthorResource>>("/{record}/edit"),
        ["manage-posts"] = Page.Route<ManageAuthorPosts>("/{record}/posts")
    };
}

public sealed class AuthorPostsRelationManager : RelationManager<User, Post>
{
    public override string Relationship => "Posts";
    public override Type? RelatedResource => typeof(AuthorPostResource);
}

public sealed class ManageAuthorPosts : ManageRelatedRecords<AuthorResource, AuthorPostsRelationManager>;
