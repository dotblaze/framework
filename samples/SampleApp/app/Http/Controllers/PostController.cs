using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class PostController : BaseController
{
    public async Task<IActionResult> Index() =>
        View(await Post.Scope(Post.Latest).With(p => p.User).Paginate(10));

    public IActionResult Create() => View(new Post());

    public async Task<IActionResult> Store(PostRequest request)
    {
        var post = new Post { UserId = (long)Auth.Id()! };
        await post.Update(new { request.Title, request.Body });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post created.");
    }

    public async Task<IActionResult> Show(Post post)
    {
        await post.Load(p => p.User);
        return View(post);
    }

    public IActionResult Edit(Post post) => Owns(post) ? View(post) : Forbid();

    public async Task<IActionResult> Update(Post post, PostRequest request)
    {
        if (!Owns(post)) return Forbid();
        await post.Update(new { request.Title, request.Body });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post updated.");
    }

    public async Task<IActionResult> Destroy(Post post)
    {
        if (!Owns(post)) return Forbid();
        await post.Delete();
        return RedirectRoute("posts.index").With("status", "Post deleted.");
    }

    // shortcut: ownership checked inline; move to a Gate policy once Phase 7 adds Gate.
    static bool Owns(Post post) => Equals(Auth.Id(), post.UserId);

    new IActionResult Forbid() => StatusCode(StatusCodes.Status403Forbidden);
}
