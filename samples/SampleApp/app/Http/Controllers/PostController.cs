using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Notifications;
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
        await Auth.User<User>()!.Notify(new PostPublished { Post = post });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post created.");
    }

    public async Task<IActionResult> Show(Post post)
    {
        await post.Load(p => p.User);
        return View(post);
    }

    public async Task<IActionResult> Edit(Post post)
    {
        await Authorize("update", post);   // PostPolicy.Update; 403 otherwise
        return View(post);
    }

    public async Task<IActionResult> Update(Post post, PostRequest request)
    {
        await Authorize("update", post);
        await post.Update(new { request.Title, request.Body });
        return RedirectRoute("posts.show", new { post = post.Id }).With("status", "Post updated.");
    }

    public async Task<IActionResult> Destroy(Post post)
    {
        await Authorize("delete", post);
        await post.Delete();
        return RedirectRoute("posts.index").With("status", "Post deleted.");
    }
}
