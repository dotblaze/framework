using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace DotBlaze.Widgets;

/// <summary>A calendar whose visible range is fetched through Live, not during <see cref="Widget.Load"/>.</summary>
public abstract class CalendarWidget : Widget
{
    public override string ColumnSpan => "full";
    public virtual string InitialView => CalendarView.DayGridMonth;
    public virtual IReadOnlyList<string> Views => [CalendarView.DayGridMonth, CalendarView.TimeGridWeek, CalendarView.TimeGridDay, CalendarView.ListWeek];
    /// <summary>An ISO date (yyyy-MM-dd), or null for today in the browser's local time zone.</summary>
    public virtual string? InitialDate => null;
    public virtual string Locale => "en";
    public virtual int FirstDay => 1;
    public virtual bool Editable => false;
    public virtual bool Selectable => false;
    public virtual Task<IReadOnlyList<CalendarEvent>> GetEvents(CalendarFetchInfo range) => Task.FromResult<IReadOnlyList<CalendarEvent>>([]);
    public virtual Task<IReadOnlyList<CalendarResource>> GetResources() => Task.FromResult<IReadOnlyList<CalendarResource>>([]);
    public virtual Task OnEventClick(string id) => Task.CompletedTask;
    public virtual Task OnDateClick(CalendarSelection selection) => Task.CompletedTask;
    public virtual Task OnSelect(CalendarSelection selection) => Task.CompletedTask;
    /// <summary>Return true only after authorizing and persisting the change; false reverts the browser's change.</summary>
    public virtual Task<bool> OnEventChange(CalendarEventChange change) => Task.FromResult(false);

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web);

    public string ConfigJson()
    {
        var views = Views;
        var initialView = InitialView;
        var date = InitialDate;
        var firstDay = FirstDay;
        CalendarValidation.View(initialView);
        if (views is null || views.Count < 1 || views.Count > CalendarView.All.Count)
            throw new ArgumentException("Choose at least one supported calendar view.", nameof(Views));
        foreach (var view in views) CalendarValidation.View(view);
        if (!views.Contains(initialView)) throw new ArgumentException("InitialView must be included in Views.", nameof(InitialView));
        if (firstDay is < 0 or > 6) throw new ArgumentException("FirstDay must be 0 (Sunday) to 6 (Saturday).", nameof(FirstDay));
        if (date is not null && (date.Length != 10 || !DateOnly.TryParseExact(date, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _)))
            throw new ArgumentException("InitialDate must be an ISO date (yyyy-MM-dd).", nameof(InitialDate));
        CalendarValidation.Text(Locale, nameof(Locale), 64);
        return JsonSerializer.Serialize(new { initialView, views, date, locale = Locale, firstDay, editable = Editable, selectable = Selectable }, Json);
    }
}

public static class CalendarView
{
    public const string DayGridMonth = "dayGridMonth", TimeGridWeek = "timeGridWeek", TimeGridDay = "timeGridDay",
        ListWeek = "listWeek", ListDay = "listDay", ListMonth = "listMonth",
        ResourceTimeGridDay = "resourceTimeGridDay", ResourceTimeGridWeek = "resourceTimeGridWeek",
        ResourceTimelineDay = "resourceTimelineDay", ResourceTimelineWeek = "resourceTimelineWeek", ResourceTimelineMonth = "resourceTimelineMonth";
    public static readonly IReadOnlyList<string> All = Array.AsReadOnly(new[]
    {
        DayGridMonth, TimeGridWeek, TimeGridDay, ListWeek, ListDay, ListMonth,
        ResourceTimeGridDay, ResourceTimeGridWeek, ResourceTimelineDay, ResourceTimelineWeek, ResourceTimelineMonth,
    });
}

/// <summary>Plain-text calendar content. ISO dates and offset-free date-times use browser-local wall clock time; End is exclusive.</summary>
public sealed class CalendarEvent
{
    public required string Id { get; init; }
    public required string Title { get; init; }
    public required string Start { get; init; }
    public string? End { get; init; }
    public bool AllDay { get; init; }
    public IReadOnlyList<string> ResourceIds { get; init; } = [];
    public string? BackgroundColor { get; init; }
    public string? TextColor { get; init; }
    public bool? Editable { get; init; }

    public void Validate()
    {
        CalendarValidation.Text(Id, nameof(Id), 256);
        CalendarValidation.Text(Title, nameof(Title), 2000);
        CalendarValidation.Range(Start, End);
        CalendarValidation.Resources(ResourceIds);
        if (BackgroundColor is not null) CalendarValidation.Text(BackgroundColor, nameof(BackgroundColor), 128);
        if (TextColor is not null) CalendarValidation.Text(TextColor, nameof(TextColor), 128);
    }
}

public sealed class CalendarResource
{
    public required string Id { get; init; }
    public required string Title { get; init; }

    public void Validate()
    {
        CalendarValidation.Text(Id, nameof(Id), 256);
        CalendarValidation.Text(Title, nameof(Title), 2000);
    }
}

/// <summary>A visible range with an exclusive End. Offset-free ISO date-times represent browser-local wall clock times.</summary>
public sealed record CalendarFetchInfo(string Start, string End, string View)
{
    public void Validate()
    {
        CalendarValidation.View(View);
        if (End is null) throw new ArgumentException("A fetch range requires an end.", nameof(End));
        if (CalendarValidation.Range(Start, End) > TimeSpan.FromDays(370))
            throw new ArgumentException("A fetch range cannot exceed 370 days.", nameof(End));
    }
}

/// <summary>A clicked date or selected range. End is exclusive; offset-free times are browser-local wall clock times.</summary>
public sealed record CalendarSelection(string Start, string? End, bool AllDay, string? ResourceId)
{
    public void Validate()
    {
        CalendarValidation.Range(Start, End);
        if (ResourceId is not null) CalendarValidation.Text(ResourceId, nameof(ResourceId), 256);
    }
}

/// <summary>A proposed move or resize. Validate and authorize before saving; End is exclusive.</summary>
public sealed record CalendarEventChange(string Id, string Start, string? End, bool AllDay, IReadOnlyList<string> ResourceIds, string Kind)
{
    public void Validate()
    {
        CalendarValidation.Text(Id, nameof(Id), 256);
        CalendarValidation.Range(Start, End);
        CalendarValidation.Resources(ResourceIds);
        if (Kind is not ("drop" or "resize")) throw new ArgumentException("Kind must be drop or resize.", nameof(Kind));
    }
}

internal static class CalendarValidation
{
    static readonly Regex IsoDate = new(@"\A[0-9]{4}-[0-9]{2}-[0-9]{2}(?:T[0-9]{2}:[0-9]{2}(?::[0-9]{2}(?:\.[0-9]{1,7})?)?(?:Z|[+-][0-9]{2}:[0-9]{2})?)?\z", RegexOptions.CultureInvariant | RegexOptions.NonBacktracking);

    internal static void Text(string? value, string name, int maxLength)
    {
        if (string.IsNullOrWhiteSpace(value) || value.Length > maxLength || value.Any(char.IsControl))
            throw new ArgumentException($"{name} must contain 1 to {maxLength} characters without control characters.", name);
    }

    internal static void View(string? view)
    {
        if (view is null || !CalendarView.All.Contains(view)) throw new ArgumentException("Unsupported calendar view.", nameof(view));
    }

    static DateTimeOffset Date(string? value, string name)
    {
        // Compare offset-free wall clock values without depending on the server's time zone.
        if (value is null || value.Length > 40 || !IsoDate.IsMatch(value) ||
            !DateTimeOffset.TryParse(value, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var date))
            throw new ArgumentException("Use an ISO date or date-time with an optional offset.", name);
        return date;
    }

    internal static TimeSpan Range(string? start, string? end)
    {
        var from = Date(start, nameof(start));
        if (end is null) return TimeSpan.Zero;
        var duration = Date(end, nameof(end)) - from;
        if (duration <= TimeSpan.Zero) throw new ArgumentException("The exclusive end must be after the start.", nameof(end));
        return duration;
    }

    internal static void Resources(IReadOnlyList<string>? ids)
    {
        if (ids is null || ids.Count > 100) throw new ArgumentException("Specify at most 100 resource IDs.", nameof(ids));
        foreach (var id in ids) Text(id, nameof(ids), 256);
    }
}
