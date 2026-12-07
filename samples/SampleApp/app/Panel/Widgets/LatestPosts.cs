using DotBlaze.Widgets;
using SampleApp.Models;

namespace SampleApp.Panel.Widgets;

/// <summary>A custom widget: its own view (resources/views/panel/latest-posts.blade.html) renders the loaded posts.</summary>
public sealed class LatestPosts : Widget
{
    public override string? Heading => "Latest posts";
    public override string? View => "/resources/views/panel/latest-posts.cshtml";
    public override string ColumnSpan => "full";
    public override string? PollingInterval => "30s";
    public override int Sort => 5;
    public IReadOnlyList<Post> Posts { get; private set; } = [];

    public override async Task Load() => Posts = (await Post.Where(p => p.UserId == (long)Auth.Id()!).OrderByDesc(p => p.Id).Take(5).Get()).ToList();
}
