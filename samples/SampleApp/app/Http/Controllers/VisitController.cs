using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

public sealed class VisitController : BaseController
{
    public async Task<IActionResult> Index(string client)
    {
        if (client is not ("vue" or "react")) return NotFound();
        var user = Auth.User<User>()!;
        var posts = await Post.Where(p => p.UserId == user.Id).OrderByDesc(p => p.Id).Get();
        var script = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Mvc.ViewFeatures.IFileVersionProvider>()
            .AddFileVersionToPath(Request.PathBase, $"/build/{client}.js");
        return Visit.Page(HttpContext, "Posts", new { posts = posts.Select(p => new { p.Id, p.Title, p.Body }) },
            script, script, new { user.Name, user.Email, flash = TempData["visit.status"] });
    }

    public sealed record Edit(long? Id, string Title, string Body, bool Delete = false);

    public async Task<IActionResult> Save([FromBody] Edit? input)
    {
        var user = Auth.User<User>()!;
        if (input == null || string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 150 ||
            string.IsNullOrWhiteSpace(input.Body) || input.Body.Length > 5000)
            return UnprocessableEntity(new { error = "Enter a title and body." });
        var post = input.Id == null ? new Post { UserId = user.Id } :
            await Post.Where(p => p.Id == input.Id && p.UserId == user.Id).FirstOrFail();
        if (input.Id != null) await Authorize(input.Delete ? "delete" : "update", post);
        if (input.Delete && input.Id != null) await post.Delete();
        else await post.Update(new { input.Title, input.Body });
        TempData["visit.status"] = input.Delete ? "Post deleted." : "Post saved.";
        return Json(new { saved = true });
    }
}
