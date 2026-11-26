using SampleApp.Models;

namespace SampleApp.LiveComponents;

/// <summary>Rendered lazily on the home page: the placeholder shows first, the counts load right after.</summary>
public class PostStats : LiveComponent
{
    public int Posts { get; set; }
    public int Authors { get; set; }

    public override async Task Mount()
    {
        // Cached for an hour; routes/console.cs also clears it every hour.
        var counts = await Cache.Remember("post-stats", TimeSpan.FromHours(1), async () =>
            new PostCounts(await Post.Query().Count(), (await Post.Query().Pluck(p => p.UserId)).Distinct().Count()));
        (Posts, Authors) = (counts.Posts, counts.Authors);
    }

    public sealed record PostCounts(int Posts, int Authors);

    public override string Placeholder() => "<p class=\"mt-6 text-sm text-gray-400\">Loading stats&hellip;</p>";
}
