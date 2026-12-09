using System.Text.Json;
using DotBlaze.Widgets;

namespace SampleApp.Tests;

public class CalendarWidgetTest
{
    sealed class Calendar : CalendarWidget { }

    sealed class ConfiguredCalendar(string view = CalendarView.DayGridMonth, IReadOnlyList<string>? views = null, string? date = null, int firstDay = 0) : CalendarWidget
    {
        public override string InitialView => view;
        public override IReadOnlyList<string> Views => views ?? base.Views;
        public override string? InitialDate => date;
        public override string Locale => "fr";
        public override int FirstDay => firstDay;
        public override bool Editable => true;
        public override bool Selectable => true;
    }

    sealed class FetchProbe : CalendarWidget
    {
        public override Task<IReadOnlyList<CalendarEvent>> GetEvents(CalendarFetchInfo range) => throw new InvalidOperationException("Load must not fetch events.");
        public override Task<IReadOnlyList<CalendarResource>> GetResources() => throw new InvalidOperationException("Load must not fetch resources.");
    }

    [Fact]
    public async Task Defaults_are_full_width_read_only_and_do_not_fetch_during_load()
    {
        var calendar = new Calendar();
        Assert.Equal("full", calendar.ColumnSpan);
        Assert.Equal("CalendarWidget", calendar.ViewName);
        await new FetchProbe().Load();
        Assert.Empty(await calendar.GetEvents(new("2026-12-01", "2027-01-01", CalendarView.DayGridMonth)));
        Assert.Empty(await calendar.GetResources());
        Assert.False(await calendar.OnEventChange(new("1", "2026-12-01", "2026-12-02", true, [], "drop")));
        await calendar.OnEventClick("1");
        await calendar.OnDateClick(new("2026-12-01", null, true, null));
        await calendar.OnSelect(new("2026-12-01", "2026-12-02", true, null));

        using var config = JsonDocument.Parse(calendar.ConfigJson());
        var root = config.RootElement;
        Assert.Equal(CalendarView.DayGridMonth, root.GetProperty("initialView").GetString());
        Assert.Equal(new[] { CalendarView.DayGridMonth, CalendarView.TimeGridWeek, CalendarView.TimeGridDay, CalendarView.ListWeek }, root.GetProperty("views").EnumerateArray().Select(v => v.GetString()));
        Assert.Equal(JsonValueKind.Null, root.GetProperty("date").ValueKind);
        Assert.Equal("en", root.GetProperty("locale").GetString());
        Assert.Equal(1, root.GetProperty("firstDay").GetInt32());
        Assert.False(root.GetProperty("editable").GetBoolean());
        Assert.False(root.GetProperty("selectable").GetBoolean());
        Assert.Equal(7, root.EnumerateObject().Count());
    }

    [Fact]
    public void Config_serializes_overrides_and_every_supported_view()
    {
        Assert.Equal(11, CalendarView.All.Count);
        Assert.Equal(CalendarView.All.Count, CalendarView.All.Distinct().Count());
        foreach (var view in CalendarView.All)
        {
            new CalendarFetchInfo("2026-12-01", "2027-01-01", view).Validate();
            using var config = JsonDocument.Parse(new ConfiguredCalendar(view, [view], "2026-12-09").ConfigJson());
            var root = config.RootElement;
            Assert.Equal(view, root.GetProperty("initialView").GetString());
            Assert.Equal("2026-12-09", root.GetProperty("date").GetString());
            Assert.Equal("fr", root.GetProperty("locale").GetString());
            Assert.Equal(0, root.GetProperty("firstDay").GetInt32());
            Assert.True(root.GetProperty("editable").GetBoolean());
            Assert.True(root.GetProperty("selectable").GetBoolean());
        }
    }

    [Fact]
    public void Config_rejects_invalid_views_dates_and_week_start()
    {
        Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(view: "agendaWeek").ConfigJson());
        Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(views: ["unknown"]).ConfigJson());
        Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(views: []).ConfigJson());
        Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(views: [CalendarView.ListWeek]).ConfigJson());
        Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(firstDay: -1).ConfigJson());
        Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(firstDay: 7).ConfigJson());
        foreach (var date in new[] { "12/09/2026", "2026-02-29", "2026-12-09T12:00:00Z", "", new string('1', 1000) })
            Assert.Throws<ArgumentException>(() => new ConfiguredCalendar(date: date).ConfigJson());
    }

    [Theory]
    [InlineData("2026-12-01", "2026-12-02")]
    [InlineData("2024-02-29", "2024-03-01")]
    [InlineData("2026-12-01T09:30", "2026-12-01T10:30")]
    [InlineData("2026-12-01T09:30:00", "2026-12-01T10:30:00")]
    [InlineData("2026-12-01T09:30:00.1234567Z", "2026-12-01T10:30:00Z")]
    [InlineData("2026-12-01T09:30:00+02:00", "2026-12-01T08:30:00Z")]
    [InlineData("2026-12-01T09:30:00-05:00", "2026-12-01T15:30:00Z")]
    public void Valid_iso_ranges_accept_dates_local_times_and_offsets(string start, string end)
    {
        new CalendarFetchInfo(start, end, CalendarView.DayGridMonth).Validate();
        new CalendarSelection(start, end, false, "room-1").Validate();
        new CalendarEventChange("event-1", start, end, false, ["room-1"], "drop").Validate();
        new CalendarEvent { Id = "event-1", Title = "Appointment", Start = start, End = end }.Validate();
    }

    [Fact]
    public void All_day_end_is_exclusive_and_optional_for_events_and_clicks()
    {
        new CalendarEvent { Id = "1", Title = "Holiday", Start = "2026-12-01", End = "2026-12-02", AllDay = true }.Validate();
        new CalendarEvent { Id = "1", Title = "Holiday", Start = "2026-12-01", AllDay = true }.Validate();
        new CalendarSelection("2026-12-01", null, true, null).Validate();
        new CalendarSelection("2026-12-01", "2026-12-02", true, null).Validate();
        new CalendarEventChange("1", "2026-12-01", null, true, [], "resize").Validate();
        Assert.Throws<ArgumentException>(() => new CalendarSelection("2026-12-01", "2026-12-01", true, null).Validate());
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("tomorrow")]
    [InlineData("12/01/2026")]
    [InlineData("2026-2-01")]
    [InlineData("2026-02-29")]
    [InlineData("2026-12-01 09:30:00")]
    [InlineData("2026-12-01T25:00:00Z")]
    [InlineData("2026-12-01T09:30:00+25:00")]
    [InlineData("2026-12-01T09:30:00Z\n")]
    public void Malformed_dates_are_rejected_at_each_payload_boundary(string? start)
    {
        Assert.Throws<ArgumentException>(() => new CalendarFetchInfo(start!, "2027-01-01", CalendarView.DayGridMonth).Validate());
        Assert.Throws<ArgumentException>(() => new CalendarSelection(start!, null, false, null).Validate());
        Assert.Throws<ArgumentException>(() => new CalendarEventChange("1", start!, null, false, [], "drop").Validate());
        Assert.Throws<ArgumentException>(() => new CalendarEvent { Id = "1", Title = "Event", Start = start! }.Validate());
    }

    [Fact]
    public void Fetch_ranges_are_ordered_and_bounded()
    {
        var start = new DateOnly(2026, 1, 1);
        new CalendarFetchInfo("2026-01-01", start.AddDays(370).ToString("yyyy-MM-dd"), CalendarView.ListMonth).Validate();
        foreach (var end in new[] { null, "2026-01-01", "2025-12-31", "invalid", start.AddDays(371).ToString("yyyy-MM-dd") })
            Assert.Throws<ArgumentException>(() => new CalendarFetchInfo("2026-01-01", end!, CalendarView.ListMonth).Validate());
        Assert.Throws<ArgumentException>(() => new CalendarFetchInfo(new string('1', 10000), "2027-01-01", CalendarView.ListWeek).Validate());
        Assert.Throws<ArgumentException>(() => new CalendarFetchInfo("2026-12-01", "2027-01-01", new string('v', 10000)).Validate());
        Assert.Throws<ArgumentException>(() => new CalendarFetchInfo("2026-12-01", "2027-01-01", null!).Validate());
        Assert.Throws<ArgumentException>(() => new CalendarFetchInfo("2026-12-01T09:00:00Z", "2026-12-01T10:00:00+02:00", CalendarView.TimeGridDay).Validate());
    }

    [Fact]
    public void Changes_reject_unbounded_ids_resources_invalid_ranges_and_unknown_kinds()
    {
        var valid = new CalendarEventChange("event-1", "2026-12-01", "2026-12-02", true, ["room-1"], "drop");
        valid.Validate();
        (valid with { Kind = "resize" }).Validate();
        foreach (var change in new[]
        {
            valid with { Id = null! }, valid with { Id = " " }, valid with { Id = new string('i', 257) },
            valid with { Start = new string('1', 10000) }, valid with { End = "invalid" }, valid with { End = valid.Start },
            valid with { Kind = "create" }, valid with { Kind = null! }, valid with { Kind = new string('k', 10000) },
            valid with { ResourceIds = null! }, valid with { ResourceIds = [""] }, valid with { ResourceIds = [null!] },
            valid with { ResourceIds = [new string('r', 257)] }, valid with { ResourceIds = Enumerable.Range(0, 101).Select(i => i.ToString()).ToArray() },
        }) Assert.Throws<ArgumentException>(() => change.Validate());
        Assert.Throws<ArgumentException>(() => new CalendarSelection(valid.Start, null, true, new string('r', 257)).Validate());
    }

    [Fact]
    public void Returned_events_and_resources_validate_and_serialize_plain_text()
    {
        var item = new CalendarEvent
        {
            Id = "event-1", Title = "<b>Plain text</b>", Start = "2026-12-01", End = "2026-12-02", AllDay = true,
            ResourceIds = ["room-1"], BackgroundColor = "#123456", TextColor = "white", Editable = false,
        };
        item.Validate();
        new CalendarResource { Id = "room-1", Title = "Room 1" }.Validate();
        using var json = JsonDocument.Parse(JsonSerializer.Serialize(item, new JsonSerializerOptions(JsonSerializerDefaults.Web)));
        Assert.Equal("<b>Plain text</b>", json.RootElement.GetProperty("title").GetString());
        Assert.Equal("room-1", json.RootElement.GetProperty("resourceIds")[0].GetString());
        Assert.False(json.RootElement.GetProperty("editable").GetBoolean());
        Assert.False(json.RootElement.TryGetProperty("html", out _));
        Assert.Throws<ArgumentException>(() => new CalendarEvent { Id = "", Title = "Event", Start = item.Start }.Validate());
        Assert.Throws<ArgumentException>(() => new CalendarEvent { Id = "1", Title = null!, Start = item.Start }.Validate());
        Assert.Throws<ArgumentException>(() => new CalendarEvent { Id = "1", Title = "Event", Start = item.Start, End = "2026-11-30" }.Validate());
        Assert.Throws<ArgumentException>(() => new CalendarEvent { Id = "1", Title = "Event", Start = item.Start, ResourceIds = [""] }.Validate());
        Assert.Throws<ArgumentException>(() => new CalendarResource { Id = "", Title = "Room" }.Validate());
        Assert.Throws<ArgumentException>(() => new CalendarResource { Id = "1", Title = new string('t', 2001) }.Validate());
    }
}
