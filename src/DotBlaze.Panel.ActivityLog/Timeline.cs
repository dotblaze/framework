using DotBlaze.ActivityLog;
using DotBlaze.Panel.Contracts;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Panel.ActivityLog;

public sealed class TimelineProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.AddMvcCore().AddApplicationPart(typeof(TimelineProvider).Assembly);
}

public sealed record AuditSubject(string Scope, string Type, string Key, IReadOnlyList<string> Fields);
public sealed record TimelineItem(DateTime Time, string Actor, string Action, Dictionary<string, Change> Changes);
public sealed record TimelineView(List<TimelineItem> Items, int Page, bool More, string Actor, string Action)
{
    public string Link(int page) => $"?history={page}&actor={Uri.EscapeDataString(Actor)}&event={Uri.EscapeDataString(Action)}";
}

/// <summary>The resolver must check history access and return null when access is denied.</summary>
public sealed class Timeline(Func<PanelView, Task<AuditSubject?>> authorize) : IRecordSection
{
    public string GetId() => "activity-timeline";
    public string View => "/Views/Activity/Timeline.blade.html";
    public void Register(Panel panel) { }

    public async Task<object?> Load(PanelView page)
    {
        if (page.Mode != "view" || page.Record is null || await authorize(page) is not { } subject) return null;
        var query = Facade.Resolve<IHttpContextAccessor>().HttpContext!.Request.Query;
        var number = int.TryParse(query["history"], out var p) && p is > 0 and <= 100000 ? p : 1;
        string Filter(string key) => query[key].ToString() is { Length: <= 192 } text ? text : "";
        var actor = Filter("actor");
        var action = Filter("event");
        var rows = await Activity.History(subject.Scope, subject.Type, subject.Key, number, 20, actor, action, true);
        return new TimelineView(rows.Take(20).Select(r => new TimelineItem(r.Time, r.ActorKey, r.ActionName,
            r.Changes.Where(c => subject.Fields.Contains(c.Key)).ToDictionary())).ToList(), number, rows.Count > 20, actor, action);
    }
}
