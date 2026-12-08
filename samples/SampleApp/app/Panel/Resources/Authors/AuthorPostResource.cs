using DotBlaze.Panel.Resources;
using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using SampleApp.Models;
using SampleApp.Panel.Resources.Posts.Schemas;
using SampleApp.Panel.Resources.Posts.Tables;
using Schema = DotBlaze.Schemas.Schema;

namespace SampleApp.Panel.Resources.Authors;

public sealed class AuthorPostResource : Resource<Post>
{
    public override string Slug => "author-posts";
    public override string Label => "Posts";
    public override ParentResourceRegistration? GetParentResourceRegistration() => ParentResourceRegistration.Make<AuthorResource>()
        .Relationship("Posts").InverseRelationship("User").Page("manage-posts");
    public override Schema Form(Schema schema) => PostForm.Configure(schema);
    public override Schema Infolist(Schema schema) => PostInfolist.Configure(schema);
    public override Table<Post> Table(Table<Post> table) => PostsTable.Configure(table);
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["create"] = Page.Route<CreateRecord<AuthorPostResource>>("/create"),
        ["view"] = Page.Route<ViewRecord<AuthorPostResource>>("/{record}"),
        ["edit"] = Page.Route<EditRecord<AuthorPostResource>>("/{record}/edit")
    };
}
