using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Notifications;
using SampleApp.Requests;

namespace SampleApp.Controllers;

public class PostController : BaseController
{
    // The list and the form are live components (app/Live/PostSearch.cs, PostForm.cs).
    public IActionResult Index() => View();

    public IActionResult Create() => View();

    public async Task<IActionResult> Store(PostRequest request)
    {
        var post = new Post { UserId = (long)Auth.Id()! };
        await post.Update(new { request.Title, request.Body });
        await Auth.User<User>()!.Notify(new PostPublished { Post = post });
        await Event.Dispatch(new Events.PostCreated(post));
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
