using DotBlaze.Widgets;
using SampleApp.Models;

namespace SampleApp.Panel.Widgets;

/// <summary>Stat cards with descriptions, icons, colors and sparklines (Filament's StatsOverviewWidget).</summary>
public sealed class PostStats : StatsOverviewWidget
{
    public override int Sort => 1;

    public override async Task<IReadOnlyList<Stat>> GetStats()
    {
        var userId = (long)Auth.Id()!;
        var posts = (await Post.Where(p => p.UserId == userId).Get()).ToList();
        var since = DateTime.UtcNow.Date.AddDays(-6);
        var perDay = Enumerable.Range(0, 7).Select(d => (double)posts.Count(p => p.CreatedAt?.Date == since.AddDays(d))).ToArray();
        var thisWeek = perDay.Sum();
        return
        [
            Stat.Make("Your posts", posts.Count).Description("Records in your workspace").Icon("heroicon-o-document-text").Url("/admin/posts"),
            Stat.Make("New this week", thisWeek).Description(thisWeek > 0 ? $"{thisWeek} created in 7 days" : "Nothing new yet")
                .DescriptionIcon(thisWeek > 0 ? "heroicon-m-arrow-trending-up" : "heroicon-m-minus", "after").Color(thisWeek > 0 ? "success" : "gray").Chart(perDay),
            Stat.Make("Average length", posts.Count > 0 ? Math.Round(posts.Average(p => p.Body.Length)) + " chars" : "—")
                .Description("Body length per post").DescriptionIcon("heroicon-m-bars-3-bottom-left", "before").Color("info").Chart(7, 3, 10, 5, 12, 4, 9),
        ];
    }
}
