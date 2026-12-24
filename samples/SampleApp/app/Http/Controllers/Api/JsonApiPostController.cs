using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;
using SampleApp.Resources;

namespace SampleApp.Controllers.Api;

/// <summary>Posts in the JSON:API format, see app/Http/Resources/PostResource.cs.</summary>
public class JsonApiPostController : BaseController
{
    public async Task<IActionResult> Index() => new PostResource().Page(await Post.Scope(Post.Latest).Paginate(10));

    public IActionResult Show(Post post) => new PostResource().One(post);
}
