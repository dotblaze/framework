# Calendar widgets

`CalendarWidget` displays events in a Panel dashboard or custom page. It uses the same MIT-licensed [Event Calendar](https://github.com/vkurko/calendar) library as Guava Calendar, bundled locally and loaded only when a calendar becomes visible. No CDN or external calendar service is used.

## Create a calendar

```csharp
using DotBlaze.Widgets;

public sealed class TeamCalendar : CalendarWidget
{
    public override string? Heading => "Team calendar";
    public override string? InitialDate => "2026-12-09";

    public override Task<IReadOnlyList<CalendarEvent>> GetEvents(CalendarFetchInfo range) =>
        Task.FromResult<IReadOnlyList<CalendarEvent>>([
            new()
            {
                Id = "meeting-1", Title = "Planning",
                Start = "2026-12-09T09:00:00", End = "2026-12-09T10:00:00"
            },
            new()
            {
                Id = "holiday-1", Title = "Holiday", AllDay = true,
                Start = "2026-12-25", End = "2026-12-26"
            }
        ]);
}
```

Register with `panel.Widgets(typeof(TeamCalendar))`, or return its type from a custom page's `GetHeaderWidgets()` / `GetFooterWidgets()`. Calendars always render through the Panel Live widget. They are not currently supported by the standalone `ComponentViews.Widget` host.

For database events, query only records visible to the current user/tenant that overlap `[range.Start, range.End)`. For an event with an end, the overlap condition is `event.Start < range.End && event.End > range.Start`. Navigation fetches a new range. Polling and `panel-widgets-refresh` reload the current range without resetting the selected view/date.

## Views and configuration

| Member | Default / purpose |
| --- | --- |
| `InitialView` | `CalendarView.DayGridMonth` |
| `Views` | Month, time-grid week/day, list week. Controls toolbar choices and server-allowed fetch views. |
| `InitialDate` | `null` (today); otherwise `yyyy-MM-dd`. |
| `Locale` | `"en"`; date labels use this locale. Toolbar labels currently use English. |
| `FirstDay` | `1` (Monday); `0` is Sunday, through `6` Saturday. |
| `Editable` | `false`; opt in to drag/drop and resize. |
| `Selectable` | `false`; opt in to range selection. |
| `ColumnSpan` | `"full"`; standard responsive widget spans also work. |
| `PollingInterval`, `IsLazy`, `CanView()` | Standard widget options. |

Supported `CalendarView` constants:

- `DayGridMonth`
- `TimeGridWeek`, `TimeGridDay`
- `ListWeek`, `ListDay`, `ListMonth`
- `ResourceTimeGridDay`, `ResourceTimeGridWeek`
- `ResourceTimelineDay`, `ResourceTimelineWeek`, `ResourceTimelineMonth`

The toolbar, grid and event defaults follow the Panel palette, active theme and light/dark mode. Narrow screens wrap the toolbar and allow horizontal calendar scrolling.

## Events and resources

`CalendarEvent` requires unique `Id`, plain-text `Title`, and ISO `Start`. It also accepts `End`, `AllDay`, `ResourceIds`, `BackgroundColor`, `TextColor`, and nullable `Editable`. Set `Editable = false` to lock a particular event; an event cannot enable editing when the widget has disabled it. Colors are ordinary CSS color values set by application code.

Events from several model types can share a calendar: combine their results and give them globally unique IDs, such as `meeting:42` and `leave:42`. The widget does not automatically infer a model or save one from an ID.

Override resources for room/team/asset views:

```csharp
public override IReadOnlyList<string> Views =>
    [CalendarView.DayGridMonth, CalendarView.ResourceTimeGridDay];

public override Task<IReadOnlyList<CalendarResource>> GetResources() =>
    Task.FromResult<IReadOnlyList<CalendarResource>>([
        new() { Id = "room-a", Title = "Room A" },
        new() { Id = "room-b", Title = "Room B" }
    ]);
```

Assign `ResourceIds = ["room-a"]` on an event. Submitted resource IDs must exist in the currently authorized resources.

## Interactions and persistence

| Hook | Called for |
| --- | --- |
| `OnEventClick(string id)` | Clicking an event. |
| `OnDateClick(CalendarSelection selection)` | Clicking a date/time cell. |
| `OnSelect(CalendarSelection selection)` | Selecting a range when `Selectable` is true. |
| `OnEventChange(CalendarEventChange change)` | A move (`Kind == "drop"`) or resize (`Kind == "resize"`). |

`CalendarSelection` contains `Start`, optional exclusive `End`, `AllDay` and optional `ResourceId`. `CalendarEventChange` contains `Id`, `Start`, optional exclusive `End`, `AllDay`, `ResourceIds` and `Kind`.

**Persistence is explicit.** Override `Editable => true` and `OnEventChange` to re-query and authorize the record, enforce application rules, save, then return `true`. The default handler returns `false`. A rejected change or failed request reverts the visual drag/resize. A failed range fetch clears stale events and offers a retry button.

See [AppointmentsCalendar](../samples/SampleApp/app/Panel/Widgets/AppointmentsCalendar.cs) for a complete owner-scoped database example. The framework rechecks widget authorization on each request, rejects unknown event IDs outside the last fetched range, and checks widget/event editability. **These checks do not replace record-level update authorization in your handler.** Also validate date-click/selection against your scheduling rules before creating any record; UI selection is untrusted input.

Event and resource titles are text, not HTML. Custom HTML renderers, automatic record-action modals, context menus and recurrence expansion are not included. This is not a complete port of Guava's API.

## Dates, limits and assets

- End dates are **exclusive**. A one-day all-day event uses `2026-12-25` → `2026-12-26`.
- The calendar uses the **browser's local time zone**. Offset-bearing event date-times are displayed there. Interaction payloads use offset-free local wall-clock strings; all-day interactions use date-only strings. There is no configurable named calendar time zone in this API. For cross-time-zone bookings, explicitly convert using your application's user/venue time-zone policy before persistence; do not interpret offset-free callbacks as UTC.
- The sample stores local wall-clock appointments, not cross-time-zone instants. Its model cast encodes the same clock ticks with UTC Kind for database storage (including PostgreSQL), and restores Unspecified Kind when reading; it does not convert time zones. For all-day appointments, enter midnight boundaries in its CRUD form.
- Fetch ranges must have increasing ISO dates and span at most 370 days. One response is limited to 5,000 events / 500 resources. IDs are limited to 256 characters, titles to 2,000, and event resource lists to 100.
- Serve `/_components/calendar.js` and `/_components/calendar.css` alongside the normal Panel assets. These are embedded in the Panel package; no application npm installation is needed.
- Generated CRUD resource pages do not have widget slots. Use a custom page or dashboard.

## Sample and verification

SampleApp provides **Showcase → Calendar** at `/admin/calendar`, and **Appointments** at `/admin/appointments`. Create an appointment, switch calendar views, click it for details, drag/resize it and reload to verify persistence. Every query and write is owner-scoped.

```sh
dotnet test tests/SampleApp.Tests/SampleApp.Tests.csproj --filter "FullyQualifiedName~CalendarWidgetTest|FullyQualifiedName~PanelCalendarTest|FullyQualifiedName~PanelShellTest"
```

With SampleApp running at `http://localhost:5080`, set `SERVER_LOG` to its development log (used only to verify a fresh test account), then run `node tests/Browser/panel.calendar.e2e.js`. The test creates its own account and appointments; do not run it against a production deployment.
