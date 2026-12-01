using System.Linq.Expressions;
using DotBlaze.Panel;
using SampleApp.Models;

namespace SampleApp.Panel;

/// <summary>Sample only: each verified user manages their own posts, not everybody's data.</summary>
public sealed class PostResource : Resource<Post>
{
    public override string Slug => "posts";
    public override string Label => "Posts";
    protected override Expression<Func<Post, long>> Key => post => post.Id;

    public PostResource()
    {
        AddField(post => post.Title, "Title", required: true);
        AddField(post => post.Body, "Body", FieldKind.Textarea, required: true, maxLength: 20000);
        AddColumn(post => post.Title, "Title", sortable: true);
        AddColumn(post => post.Id, "ID", sortable: true);
        AddColumn(post => post.CreatedAt, "Created", sortable: true);
    }

    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<bool> CanCreate() => CanView();
    protected override Query<Post> Query() => Post.Where(post => post.UserId == (long)Auth.Id()!);
    protected override Query<Post> Search(Query<Post> query, string term) =>
        query.Where(post => term == "" || post.Title.Contains(term) || post.Body.Contains(term));
    protected override Post NewModel() => new() { UserId = (long)Auth.Id()! };
    protected override Task<bool> CanEdit(Post record) => Gate.Allows("update", record);
    protected override Task<bool> CanDelete(Post record) => Gate.Allows("delete", record);
}
