using DotBlaze.Widgets;
using SampleApp.Models;

namespace SampleApp.Panel.Widgets;

/// <summary>A line chart with a filter (Filament's ChartWidget): the select reloads the data through the live widget.</summary>
public sealed class PostsChart : ChartWidget
{
    public override string? Heading => "Posts created";
    public override string? Description => "Your posts per day";
    public override string Type => ChartType.Line;
    public override string Color => "primary";
    public override string? MaxHeight => "260px";
    public override int Sort => 2;

    public override IReadOnlyDictionary<string, string>? GetFilters() => new Dictionary<string, string>
    {
        ["week"] = "Last 7 days",
        ["month"] = "Last 30 days",
    };

    protected override async Task<ChartData> GetDataAsync()
    {
        var days = Filter == "month" ? 30 : 7;
        var since = DateTime.UtcNow.Date.AddDays(1 - days);
        var userId = (long)Auth.Id()!;
        var created = (await Post.Where(p => p.UserId == userId && p.CreatedAt >= since).Get()).Select(p => p.CreatedAt!.Value.Date).ToList();
        var range = Enumerable.Range(0, days).Select(d => since.AddDays(d)).ToArray();
        return ChartData.Make(range.Select(d => d.ToString("MMM d", System.Globalization.CultureInfo.InvariantCulture)),
            ChartDataset.Make("Posts", range.Select(d => (double)created.Count(c => c == d)).ToArray()).Set("fill", true).Set("tension", 0.35));
    }
}

/// <summary>A doughnut chart: posts with and without a cover image.</summary>
public sealed class PostCoversChart : ChartWidget
{
    public override string? Heading => "Covers";
    public override string Type => ChartType.Doughnut;
    public override string? MaxHeight => "260px";
    public override int Sort => 3;

    protected override async Task<ChartData> GetDataAsync()
    {
        var userId = (long)Auth.Id()!;
        var posts = (await Post.Where(p => p.UserId == userId).Get()).ToList();
        var withCover = posts.Count(p => p.CoverPath != null);
        return ChartData.Make(["With cover", "Without cover"], ChartDataset.Make("Posts", withCover, posts.Count - withCover));
    }
}
