using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers.Api;

/// <summary>A small JSON API, in routes/api.cs: the "api" middleware group (cookie CSRF, throttle:api).</summary>
public class PostController : BaseController
{
    public async Task<IActionResult> Index() => Json(await Post.Scope(Post.Latest).With(p => p.User).Paginate(10));

    public IActionResult Show(Post post) => Json(post);

    /// <summary>Needs a token with the "posts:create" ability (or the login cookie).</summary>
    public async Task<IActionResult> Store(Requests.PostRequest request)
    {
        var user = Auth.User<User>()!;
        var post = new Post { UserId = user.Id };
        await post.Update(new { request.Title, request.Body });
        await Event.Dispatch(new Events.PostCreated(post));
        return Created($"/api/posts/{post.Id}", post);
    }
}
