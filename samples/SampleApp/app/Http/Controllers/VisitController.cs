using Microsoft.AspNetCore.Mvc;
using SampleApp.Models;

namespace SampleApp.Controllers;

public sealed class VisitController : BaseController
{
    static bool Supported(string client) => client is "vue" or "react" or "inertia-vue" or "inertia-react";

    public async Task<IActionResult> Index(string client)
    {
        if (!Supported(client)) return NotFound();
        var user = Auth.User<User>()!;
        var posts = await Post.Where(p => p.UserId == user.Id).OrderByDesc(p => p.Id).Get();
        var script = HttpContext.RequestServices.GetRequiredService<Microsoft.AspNetCore.Mvc.ViewFeatures.IFileVersionProvider>()
            .AddFileVersionToPath(Request.PathBase, $"/build/{client}.js");
        var rows = posts.Select(p => new { p.Id, p.Title, p.Body });
        if (client.StartsWith("inertia-"))
            return Inertia.Page(HttpContext, "Posts", () => new
            {
                client, posts = rows, user = new { user.Name, user.Email },
                status = TempData["visit.status"],
                errors = TempData["visit.error"] is string message ? new { post = message } : (object)new { }
            }, script, script);
        return Visit.Page(HttpContext, "Posts", new { posts = rows },
            script, script, new { user.Name, user.Email, flash = TempData["visit.status"] });
    }

    public sealed record Edit(long? Id, string Title, string Body, bool Delete = false, string? Client = null);

    public async Task<IActionResult> Save([FromBody] Edit? input)
    {
        var user = Auth.User<User>()!;
        var inertia = Request.Headers["X-Inertia"] == "true";
        if (inertia && (input?.Client is not { } client || !Supported(client) || !client.StartsWith("inertia-")))
            return BadRequest();
        IActionResult Back() => Inertia.SeeOther(HttpContext, $"{Request.PathBase}/_visit/{input!.Client}");
        if (input == null || input.Delete && input.Id == null || string.IsNullOrWhiteSpace(input.Title) || input.Title.Length > 150 ||
            string.IsNullOrWhiteSpace(input.Body) || input.Body.Length > 5000)
        {
            const string error = "Enter a title and body.";
            if (!inertia) return UnprocessableEntity(new { error });
            TempData["visit.error"] = error;
            return Back();
        }
        var post = input.Id == null ? new Post { UserId = user.Id } :
            await Post.Where(p => p.Id == input.Id && p.UserId == user.Id).FirstOrFail();
        if (input.Id != null) await Authorize(input.Delete ? "delete" : "update", post);
        if (input.Delete && input.Id != null) await post.Delete();
        else await post.Update(new { input.Title, input.Body });
        TempData["visit.status"] = input.Delete ? "Post deleted." : "Post saved.";
        return inertia ? Back() : Json(new { saved = true });
    }
}
