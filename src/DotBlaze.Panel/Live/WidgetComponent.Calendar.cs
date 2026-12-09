using System.Text.Json;
using DotBlaze.Widgets;

namespace DotBlaze.Panel.Live;

public sealed partial class WidgetComponent
{
    [Locked] public CalendarFetchInfo? CalendarRange { get; set; }
    static readonly JsonSerializerOptions CalendarJson = new(JsonSerializerDefaults.Web);

    public async Task CalendarFetch(CalendarFetchInfo range, string requestId)
    {
        ValidateCalendarRequest(requestId);
        var calendar = await ResolveCalendar();
        if (range is null) throw new LiveException("Invalid calendar range.");
        ValidateCalendar(range.Validate);
        if (!calendar.Views.Contains(range.View)) throw new LiveException("Calendar view is not enabled.");
        var events = await calendar.GetEvents(range);
        var resources = await calendar.GetResources();
        if (events.Count > 5000 || resources.Count > 500) throw new LiveException("Too many calendar items. Narrow the query.");
        foreach (var item in events) item.Validate();
        foreach (var item in resources) item.Validate();
        if (events.Select(e => e.Id).Distinct().Count() != events.Count || resources.Select(r => r.Id).Distinct().Count() != resources.Count)
            throw new LiveException("Calendar IDs must be unique.");
        CalendarRange = range;
        Dispatch("panel-calendar-response", new { requestId, events, resources });
        SkipRender();
    }

    public async Task CalendarInteract(string kind, JsonElement payload, string requestId)
    {
        ValidateCalendarRequest(requestId);
        var calendar = await ResolveCalendar();
        var accepted = true;
        switch (kind)
        {
            case "eventClick":
                var id = ReadCalendar<string>(payload);
                await CalendarEventInRange(calendar, id);
                await calendar.OnEventClick(id);
                break;
            case "dateClick":
            case "select":
                var selection = ReadCalendar<CalendarSelection>(payload);
                ValidateCalendar(selection.Validate);
                if (kind == "select" && !calendar.Selectable) throw new LiveException("Calendar selection is disabled.");
                await ValidateResource(calendar, selection.ResourceId is { } resource ? [resource] : []);
                if (kind == "select") await calendar.OnSelect(selection);
                else await calendar.OnDateClick(selection);
                break;
            case "change":
                var change = ReadCalendar<CalendarEventChange>(payload);
                ValidateCalendar(change.Validate);
                if (!calendar.Editable) throw new LiveException("Calendar editing is disabled.");
                var original = await CalendarEventInRange(calendar, change.Id);
                if (original.Editable == false) throw new LiveException("This event cannot be edited.");
                await ValidateResource(calendar, change.ResourceIds);
                // The application's handler must re-authorize the record and persist the change.
                accepted = await calendar.OnEventChange(change);
                break;
            default: throw new LiveException("Unknown calendar interaction.");
        }
        Dispatch("panel-calendar-response", new { requestId, accepted });
        SkipRender();
    }

    async Task<CalendarWidget> ResolveCalendar() => await runtime.LiveWidget(PanelId, WidgetType) as CalendarWidget
        ?? throw new LiveException("Not a calendar widget.");

    async Task<CalendarEvent> CalendarEventInRange(CalendarWidget calendar, string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 256 || CalendarRange is null) throw new LiveException("Unknown calendar event.");
        ValidateCalendar(CalendarRange.Validate);
        return (await calendar.GetEvents(CalendarRange)).FirstOrDefault(e => e.Id == id)
            ?? throw new LiveException("Unknown calendar event.");
    }

    static async Task ValidateResource(CalendarWidget calendar, IReadOnlyList<string> ids)
    {
        if (ids.Count == 0) return;
        var allowed = (await calendar.GetResources()).Select(r => r.Id).ToHashSet();
        if (ids.Any(id => !allowed.Contains(id))) throw new LiveException("Unknown calendar resource.");
    }

    static T ReadCalendar<T>(JsonElement payload)
    {
        if (payload.GetRawText().Length > 16384) throw new LiveException("Calendar payload is too large.");
        try { return payload.Deserialize<T>(CalendarJson) ?? throw new LiveException("Invalid calendar payload."); }
        catch (JsonException) { throw new LiveException("Invalid calendar payload."); }
    }

    static void ValidateCalendarRequest(string id)
    {
        if (string.IsNullOrWhiteSpace(id) || id.Length > 100) throw new LiveException("Invalid calendar request.");
    }

    static void ValidateCalendar(System.Action validate)
    {
        try { validate(); }
        catch (ArgumentException) { throw new LiveException("Invalid calendar data."); }
    }
}
