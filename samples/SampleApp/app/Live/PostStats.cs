using SampleApp.Models;

namespace SampleApp.LiveComponents;

/// <summary>Rendered lazily on the home page: the placeholder shows first, the counts load right after.</summary>
public class PostStats : LiveComponent
{
    public int Posts { get; set; }
    public int Authors { get; set; }

    public override async Task Mount()
    {
        Posts = await Post.Query().Count();
        Authors = (await Post.Query().Pluck(p => p.UserId)).Distinct().Count();
    }

    public override string Placeholder() => "<p class=\"mt-6 text-sm text-gray-400\">Loading stats&hellip;</p>";
}
