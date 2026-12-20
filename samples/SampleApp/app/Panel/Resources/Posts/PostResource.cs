using DotBlaze.Panel.Resources.Pages;
using DotBlaze.Tables;
using SampleApp.Models;
using SampleApp.Panel.Resources.Posts.Pages;
using SampleApp.Panel.Resources.Posts.Schemas;
using SampleApp.Panel.Resources.Posts.Tables;

namespace SampleApp.Panel.Resources.Posts;
using Schema = DotBlaze.Schemas.Schema;

/// <summary>Verified users manage their own records; this is not a global administrator policy.</summary>
public sealed class PostResource : DotBlaze.Panel.Resources.Resource<Post>
{
    public override string NavigationGroup => "Content";
    protected override System.Linq.Expressions.Expression<Func<Post, bool>> GlobalSearch(string term) =>
        p => p.Title.Contains(term);
    protected override string GlobalSearchTitle(Post record) => record.Title;
    public override Schema Form(Schema schema) => PostForm.Configure(schema);
    public override Schema Infolist(Schema schema) => PostInfolist.Configure(schema);
    public override Table<Post> Table(Table<Post> table) => PostsTable.Configure(table);
    public override Query<Post> GetQuery() => Post.Where(post => post.UserId == (long)Auth.Id()!);
    protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
    public override IReadOnlyList<Type> GetRelations() => [typeof(RelationManagers.TagsRelationManager)];
    public override IReadOnlyDictionary<string, PageRegistration> GetPages() => new Dictionary<string, PageRegistration>
    {
        ["index"] = Page.Route<ListPosts>("/"),
        ["create"] = Page.Route<CreatePost>("/create"),
        ["view"] = Page.Route<ViewPost>("/{record}"),
        ["edit"] = Page.Route<EditPost>("/{record}/edit")
    };
}
