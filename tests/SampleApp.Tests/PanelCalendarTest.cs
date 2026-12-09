using System.Net;
using System.Text.Json;
using DotBlaze;
using DotBlaze.Widgets;
using SampleApp.Models;

namespace SampleApp.Tests;

[Collection("app")]
public class PanelCalendarTest(BlogApp app) : IClassFixture<BlogApp>
{
    static readonly CalendarFetchInfo Range = new("2026-12-01", "2027-01-01", CalendarView.DayGridMonth);
    static JsonElement Reply(LiveDriver live) => live.Effects.GetProperty("dispatches").EnumerateArray()
        .Single(e => e.GetProperty("name").GetString() == "panel-calendar-response").GetProperty("data");

    [Theory]
    [InlineData(DateTimeKind.Unspecified)]
    [InlineData(DateTimeKind.Local)]
    [InlineData(DateTimeKind.Utc)]
    public void Wall_clock_cast_preserves_ticks_without_timezone_conversion(DateTimeKind kind)
    {
        var cast = new AppointmentWallClockCast();
        var input = new DateTime(2026, 12, 9, 9, 30, 0, kind);
        var stored = (DateTime)cast.ConvertToProvider(input)!;
        Assert.Equal(DateTimeKind.Utc, stored.Kind);
        Assert.Equal(input.Ticks, stored.Ticks);
        var loaded = (DateTime)cast.ConvertFromProvider(stored)!;
        Assert.Equal(DateTimeKind.Unspecified, loaded.Kind);
        Assert.Equal(input.Ticks, loaded.Ticks);
    }

    [Fact]
    public async Task Timed_form_and_range_query_preserve_wall_clock_values()
    {
        var browser = await app.SignUp("calendar-wall-clock@example.test");
        var data = new Dictionary<string, string> { ["Title"] = "Wall-clock form", ["StartsAt"] = "2026-12-09T09:30", ["EndsAt"] = "2026-12-09T10:30", ["Room"] = "room-a" };
        Assert.Equal("/admin/appointments", (await browser.Submit("/admin/appointments/create", "/admin/appointments/create", data)).Location());
        var saved = await app.Run(() => Appointment.Where(a => a.Title == "Wall-clock form").FirstOrFail());
        Assert.Equal(new DateTime(2026, 12, 9, 9, 30, 0), saved.StartsAt);
        Assert.Equal(DateTimeKind.Unspecified, saved.StartsAt.Kind);
        var live = await LiveDriver.Find(browser, "/admin/calendar", "panel::widget");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("CalendarFetch", Range, "wall-clock-fetch")).StatusCode);
        Assert.Equal("2026-12-09T09:30:00", Reply(live).GetProperty("events")[0].GetProperty("start").GetString());
    }

    [Fact]
    public async Task All_day_form_requires_midnight_boundaries()
    {
        var browser = await app.SignUp("calendar-all-day@example.test");
        var data = new Dictionary<string, string> { ["Title"] = "All-day test", ["StartsAt"] = "2026-12-09T09:00", ["EndsAt"] = "2026-12-10T10:00", ["AllDay"] = "true", ["Room"] = "room-a" };
        Assert.Equal(HttpStatusCode.UnprocessableEntity, (await browser.Submit("/admin/appointments/create", "/admin/appointments/create", data)).StatusCode);
        data["StartsAt"] = "2026-12-09T00:00"; data["EndsAt"] = "2026-12-10T00:00";
        Assert.Equal("/admin/appointments", (await browser.Submit("/admin/appointments/create", "/admin/appointments/create", data)).Location());
    }

    [Fact]
    public async Task Calendar_fetch_change_and_authorization_round_trip()
    {
        var email = "calendar-owner@example.test";
        var browser = await app.SignUp(email);
        var other = await app.SignUp("calendar-other@example.test");
        long id = 0, otherId = 0;
        await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == email).First();
            var stranger = await User.Where(u => u.Email == "calendar-other@example.test").First();
            var appointment = new Appointment { UserId = user!.Id, Title = "<img src=x onerror=alert(1)>", StartsAt = new(2026, 12, 9, 9, 0, 0), EndsAt = new(2026, 12, 9, 10, 0, 0) };
            await appointment.Save(); id = appointment.Id;
            var hidden = new Appointment { UserId = stranger!.Id, Title = "Private", StartsAt = appointment.StartsAt, EndsAt = appointment.EndsAt };
            await hidden.Save(); otherId = hidden.Id;
        });
        var html = await browser.GetStringAsync("/admin/calendar");
        Assert.Contains("data-db-calendar", html);
        Assert.Contains("data-calendar-options", html);
        foreach (var asset in new[] { "calendar.js", "calendar.css" })
            Assert.Equal(HttpStatusCode.OK, (await browser.GetAsync("/_components/" + asset)).StatusCode);
        var live = await LiveDriver.Find(browser, "/admin/calendar", "panel::widget");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("CalendarFetch", Range, "fetch-1")).StatusCode);
        var events = Reply(live).GetProperty("events");
        Assert.Single(events.EnumerateArray());
        Assert.Equal(id.ToString(), events[0].GetProperty("id").GetString());
        Assert.Equal(2, Reply(live).GetProperty("resources").GetArrayLength());
        Assert.Equal(HttpStatusCode.OK, (await live.Call("CalendarInteract", "eventClick", id.ToString(), "click-1")).StatusCode);
        var change = new CalendarEventChange(id.ToString(), "2026-12-10T11:00:00", "2026-12-10T12:00:00", false, ["room-b"], "drop");
        Assert.Equal(HttpStatusCode.OK, (await live.Call("CalendarInteract", "change", change, "move-1")).StatusCode);
        Assert.True(Reply(live).GetProperty("accepted").GetBoolean());
        await app.Run(async () =>
        {
            var saved = await Appointment.Find(id);
            Assert.Equal(new DateTime(2026, 12, 10, 11, 0, 0), saved!.StartsAt);
            Assert.Equal(DateTimeKind.Unspecified, saved.StartsAt.Kind);
            Assert.Equal("room-b", saved.Room);
        });
        var denied = await live.Call("CalendarInteract", "change", change with { Id = otherId.ToString() }, "move-forged");
        Assert.False(denied.IsSuccessStatusCode);
        Assert.False((await live.Call("CalendarFetch", Range with { End = "2030-01-01" }, "bad-range")).IsSuccessStatusCode);
        Assert.False((await live.Call("CalendarFetch", Range with { View = CalendarView.ListMonth }, "disabled-view")).IsSuccessStatusCode);
        Assert.False((await live.Call("CalendarInteract", "change", change with { ResourceIds = ["unknown"] }, "bad-room")).IsSuccessStatusCode);
        Assert.False((await live.Call("CalendarInteract", "select", new CalendarSelection("2026-12-09", "2026-12-10", true, null), "disabled-select")).IsSuccessStatusCode);
        Assert.Equal(HttpStatusCode.OK, (await live.Call("CalendarInteract", "dateClick", new CalendarSelection("2026-12-09", null, true, null), "date-click")).StatusCode);
        Assert.False((await live.Call("CalendarInteract", "change", change with { End = "2026-12-01" }, "bad-end")).IsSuccessStatusCode);
        Assert.False((await live.Set(new { CalendarRange = Range })).IsSuccessStatusCode);
        Assert.False((await live.Call("CalendarInteract", "change", (object?)null, "bad-null")).IsSuccessStatusCode);
        var rejected = change with { End = "2027-03-01T12:00:00" };
        Assert.Equal(HttpStatusCode.OK, (await live.Call("CalendarInteract", "change", rejected, "reject")).StatusCode);
        Assert.False(Reply(live).GetProperty("accepted").GetBoolean());
        var otherLive = await LiveDriver.Find(other, "/admin/calendar", "panel::widget");
        await otherLive.Call("CalendarFetch", Range, "other-fetch");
        Assert.Equal(otherId.ToString(), Reply(otherLive).GetProperty("events")[0].GetProperty("id").GetString());
        await app.Run(async () =>
        {
            var user = await User.Where(u => u.Email == email).First();
            user!.EmailVerifiedAt = null; await user.Save();
        });
        Assert.False((await live.Call("CalendarFetch", Range, "revoked")).IsSuccessStatusCode);
    }
}
