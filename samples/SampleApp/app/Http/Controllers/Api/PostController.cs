using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers.Api;

/// <summary>A small JSON API, in routes/api.cs: the "api" middleware group (no CSRF, throttle:api).</summary>
public class PostController : BaseController
{
    public async Task<IActionResult> Index() => Json(await Post.Scope(Post.Latest).With(p => p.User).Paginate(10));

    public IActionResult Show(Post post) => Json(post);
}
