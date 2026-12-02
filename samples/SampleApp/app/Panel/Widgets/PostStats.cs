using DotBlaze.Widgets;
using SampleApp.Models;

namespace SampleApp.Panel.Widgets;

public sealed class PostStats : StatsOverviewWidget
{
    public override async Task<IReadOnlyList<Stat>> GetStats() =>
        [Stat.Make("Your posts", await Post.Where(p => p.UserId == (long)Auth.Id()!).Count()).Description("Records in your workspace")];
}
