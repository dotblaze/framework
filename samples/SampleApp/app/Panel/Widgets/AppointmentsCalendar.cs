using System.Globalization;
using DotBlaze.Widgets;
using SampleApp.Models;

namespace SampleApp.Panel.Widgets;

public sealed class AppointmentsCalendar : CalendarWidget
{
    public override string? Heading => "Your appointments";
    public override string? Description => "Local time. Drag to move, resize to change duration, or click an event for details. Use Appointments to create and edit records.";
    public override bool Editable => true;
    public override IReadOnlyList<string> Views => [CalendarView.DayGridMonth, CalendarView.TimeGridWeek, CalendarView.TimeGridDay, CalendarView.ListWeek, CalendarView.ResourceTimeGridDay, CalendarView.ResourceTimelineWeek];
    public override Task<bool> CanView() => Task.FromResult(Auth.User<User>()?.EmailVerifiedAt is not null);
    public override Task<IReadOnlyList<CalendarResource>> GetResources() => Task.FromResult<IReadOnlyList<CalendarResource>>([
        new() { Id = "room-a", Title = "Room A" }, new() { Id = "room-b", Title = "Room B" }
    ]);

    public override async Task<IReadOnlyList<CalendarEvent>> GetEvents(CalendarFetchInfo range)
    {
        var start = LocalDate(range.Start); var end = LocalDate(range.End);
        var records = await Appointment.Where(a => a.UserId == (long)Auth.Id()! && a.StartsAt < end && a.EndsAt > start).Take(500).Get();
        return records.Select(a => new CalendarEvent
        {
            Id = a.Id.ToString(CultureInfo.InvariantCulture), Title = a.Title,
            Start = Format(a.StartsAt, a.AllDay), End = Format(a.EndsAt, a.AllDay),
            AllDay = a.AllDay, ResourceIds = [a.Room],
        }).ToArray();
    }

    public override async Task OnEventClick(string id)
    {
        var record = await Owned(id);
        if (record is null) throw new AuthorizationException();
        DotBlaze.Notifications.Notification.Make().Title(record.Title)
            .Body($"{record.StartsAt:yyyy-MM-dd HH:mm} – {record.EndsAt:yyyy-MM-dd HH:mm} · {record.Room}").Send();
    }

    public override async Task<bool> OnEventChange(CalendarEventChange change)
    {
        var record = await Owned(change.Id);
        if (record is null || change.End is null || change.ResourceIds.Count != 1 || change.ResourceIds[0] is not ("room-a" or "room-b")) return false;
        var start = LocalDate(change.Start); var end = LocalDate(change.End);
        if (end <= start || end - start > TimeSpan.FromDays(31)) return false;
        record.StartsAt = start; record.EndsAt = end; record.AllDay = change.AllDay; record.Room = change.ResourceIds[0];
        await record.Save();
        return true;
    }

    static async Task<Appointment?> Owned(string id) => long.TryParse(id, out var key)
        ? await Appointment.Where(a => a.Id == key && a.UserId == (long)Auth.Id()!).First() : null;
    // This sample stores local wall-clock appointments, not cross-time-zone instants.
    static DateTime LocalDate(string value) => DateTime.SpecifyKind(DateTimeOffset.Parse(value, CultureInfo.InvariantCulture).DateTime, DateTimeKind.Unspecified);
    static string Format(DateTime date, bool allDay) => date.ToString(allDay ? "yyyy-MM-dd" : "yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
}
