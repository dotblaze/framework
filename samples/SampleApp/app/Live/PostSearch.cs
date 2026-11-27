using SampleApp.Models;

namespace SampleApp.LiveComponents;

/// <summary>The posts list: live search, pagination, and deleting your own posts without a page load.</summary>
public class PostSearch : LiveComponent
{
    [Url("search", History = true)] public string Search { get; set; } = "";
    [Url("page", History = true)] public int Page { get; set; } = 1;

    /// <summary>Loaded before each render; not state (no public setter).</summary>
    public Paginator<Post> Results { get; private set; } = null!;

    public override async Task Rendering()
    {
        var term = Search.Trim();
        Results = await Post.Scope(Post.Latest)
            .Where(p => term == "" || p.Title.Contains(term) || p.Body.Contains(term))
            .With(p => p.User)
            .Paginate(10, Page);
    }

    // A new search starts at the first page.
    public void UpdatedSearch() => Page = 1;

    public void GoToPage(int page) => Page = Math.Max(1, page);

    /// <summary>Someone published a post (broadcast on the "posts" channel, forwarded by the layout): show it.</summary>
    [On("post-created")]
    public void Refresh() { }

    public async Task Delete(long id)
    {
        var post = await Post.FindOrFail(id);
        await Gate.Authorize("delete", post);   // PostPolicy; 403 for someone else's post
        await post.Delete();
        Dispatch("post-deleted", new { id });
    }
}
