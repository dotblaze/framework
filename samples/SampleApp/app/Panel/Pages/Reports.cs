using DotBlaze.Actions;
using DotBlaze.Panel.Pages;
using DotBlaze.Widgets;
using SampleApp.Models;
using SampleApp.Panel.Widgets;

namespace SampleApp.Panel.Pages;

/// <summary>A custom panel page at /admin/reports: a header chart widget, its own view and a navigation badge.</summary>
public sealed class Reports : Page
{
    public override string? Subheading => "How your writing is going";
    public override string? NavigationIcon => "heroicon-o-chart-bar";
    public override string? NavigationGroup => "Insights";
    public override int NavigationSort => 1;
    public override string? View => "/resources/views/panel/reports.cshtml";
    public override IReadOnlyList<Type> GetHeaderWidgets() => [typeof(PostsChart), typeof(PostCoversChart)];
    public override IReadOnlyDictionary<string, string> GetBreadcrumbs() => new Dictionary<string, string> { ["/admin"] = "Dashboard", ["/admin/reports"] = "Reports" };
    public override IReadOnlyList<DotBlaze.Actions.Action> GetHeaderActions() =>
        [DotBlaze.Actions.Action.Make("posts").Label("Open posts").Url("/admin/posts").Icon("heroicon-m-document-text")];

    public int Words { get; private set; }
    public int Posts { get; private set; }

    public override async Task Mount()
    {
        var posts = (await Post.Where(p => p.UserId == (long)Auth.Id()!).Get()).ToList();
        Posts = posts.Count;
        Words = posts.Sum(p => p.Body.Split(' ', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    public override async Task<string?> GetNavigationBadge() => (await Post.Where(p => p.UserId == (long)Auth.Id()!).Count()) is var count and > 0 ? count.ToString() : null;
}
