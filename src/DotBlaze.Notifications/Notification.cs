using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Notifications;

/// <summary>
/// A panel notification, like Filament's: <c>Notification.Make().Title("Saved").Body("…").Success().Send()</c> shows a
/// toast on the next panel page (or at once after a live action); <c>.SendToDatabase(user)</c> stores it for the
/// notifications slide-over, and <c>.Broadcast(user)</c> shows it in the user's open panel tabs in real time.
/// </summary>
public sealed class Notification
{
    internal const string TempDataKey = "panel.notifications";
    /// <summary>
    /// The browser event the panel shows as a toast: from a live component, <c>Dispatch(Notification.BrowserEvent, notification.ToArray())</c>
    /// shows the notification at once.
    /// </summary>
    public const string BrowserEvent = "panel-notification";
    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web) { DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull };

    public string IdValue { get; private set; } = Guid.NewGuid().ToString("N");
    public string? TitleText { get; private set; }
    public string? BodyText { get; private set; }
    /// <summary>success, danger, warning, info, or null for a plain notification.</summary>
    public string? StatusName { get; private set; }
    public string? IconName { get; private set; }
    public string? IconColorName { get; private set; }
    /// <summary>A panel color that tints the whole notification.</summary>
    public string? ColorName { get; private set; }
    /// <summary>Milliseconds before the toast closes; null keeps it until closed.</summary>
    public int? DurationMilliseconds { get; private set; } = 6000;
    public IReadOnlyList<NotificationAction> ActionList { get; private set; } = [];

    public static Notification Make(string? id = null) => new() { IdValue = id is null ? Guid.NewGuid().ToString("N") : SafeId(id) };
    public Notification Id(string id) { IdValue = SafeId(id); return this; }
    public Notification Title(string value) { TitleText = value; return this; }
    public Notification Body(string? value) { BodyText = value; return this; }
    public Notification Status(string status)
    {
        if (status is not ("success" or "danger" or "warning" or "info")) throw new ArgumentException("Use success, danger, warning or info.", nameof(status));
        StatusName = status; return this;
    }
    public Notification Success() => Status("success");
    public Notification Danger() => Status("danger");
    public Notification Warning() => Status("warning");
    public Notification Info() => Status("info");
    public Notification Icon(string icon) { IconName = icon; return this; }
    public Notification IconColor(string color) { IconColorName = SafeColor(color); return this; }
    public Notification Color(string color) { ColorName = SafeColor(color); return this; }
    public Notification Duration(int milliseconds) { DurationMilliseconds = Math.Max(milliseconds, 0); return this; }
    public Notification Seconds(double seconds) => Duration((int)(seconds * 1000));
    /// <summary>Keeps the toast open until the user closes it.</summary>
    public Notification Persistent() { DurationMilliseconds = null; return this; }
    public Notification Actions(params NotificationAction[] actions) { ActionList = actions; return this; }

    /// <summary>The icon shown: the explicit icon, or the status icon.</summary>
    public string? ResolvedIcon => IconName ?? StatusName switch
    {
        "success" => "heroicon-o-check-circle", "danger" => "heroicon-o-x-circle", "warning" => "heroicon-o-exclamation-circle",
        "info" => "heroicon-o-information-circle", _ => null,
    };
    public string? ResolvedIconColor => IconColorName ?? StatusName ?? (IconName is null ? null : "gray");

    /// <summary>Flashes the notification to the session: the next panel page (or the current live update) shows it as a toast.</summary>
    public void Send()
    {
        var context = Facade.Resolve<IHttpContextAccessor>().HttpContext ?? throw new InvalidOperationException("Notifications require an HTTP request.");
        var data = context.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(context);
        var pending = Read(data.Peek(TempDataKey) as string);
        pending.RemoveAll(n => n.IdValue == IdValue);
        pending.Add(this);
        data[TempDataKey] = JsonSerializer.Serialize(pending.Select(n => n.ToArray()), Json);
        // The original flash keys, for views that still read them.
        data["panel.status"] = TitleText ?? "";
        data["panel.status-type"] = StatusName ?? "info";
        // Expire with the other flash data after the next request, read or not (the framework's "_flashed" list).
        var flashed = data.Peek("_flashed") is string keys ? JsonSerializer.Deserialize<List<string>>(keys) ?? [] : [];
        foreach (var key in new[] { TempDataKey, "panel.status", "panel.status-type" }) if (!flashed.Contains(key)) flashed.Add(key);
        data["_flashed"] = JsonSerializer.Serialize(flashed);
        data.Save();
    }

    /// <summary>The notifications flashed for this request. peek leaves them for the next request.</summary>
    public static IReadOnlyList<Notification> Pending(HttpContext context, bool peek = false)
    {
        var data = context.RequestServices.GetRequiredService<ITempDataDictionaryFactory>().GetTempData(context);
        var json = (peek ? data.Peek(TempDataKey) : data[TempDataKey]) as string;
        if (!peek && json is not null) { data.Remove("panel.status"); data.Remove("panel.status-type"); }
        return Read(json);
    }

    static List<Notification> Read(string? json)
    {
        if (string.IsNullOrEmpty(json)) return [];
        try { return JsonSerializer.Deserialize<List<JsonElement>>(json, Json)?.Select(FromArray).ToList() ?? []; }
        catch (JsonException) { return []; }
    }

    /// <summary>Stores the notification for each recipient's notifications slide-over (the "database" channel).</summary>
    public async Task SendToDatabase(object recipients, bool isEventDispatched = false)
    {
        await global::DotBlaze.Notification.SendNow(recipients, new PanelDatabaseNotification(this), ["database"]);
        if (isEventDispatched) await global::DotBlaze.Notification.SendNow(recipients, new PanelDatabaseNotification(this, refresh: true), ["broadcast"]);
    }

    /// <summary>Sends the notification to each recipient's open panel tabs in real time (the "broadcast" channel).</summary>
    public Task Broadcast(object recipients) => global::DotBlaze.Notification.SendNow(recipients, new PanelDatabaseNotification(this), ["broadcast"]);

    /// <summary>The notification as stored data, in Filament's database format.</summary>
    public Dictionary<string, object?> ToArray() => new()
    {
        ["id"] = IdValue, ["title"] = TitleText, ["body"] = BodyText, ["status"] = StatusName, ["icon"] = IconName, ["iconColor"] = IconColorName,
        ["color"] = ColorName, ["duration"] = DurationMilliseconds is int d ? d : "persistent",
        ["actions"] = ActionList.Select(a => a.ToArray()).ToArray(), ["format"] = "filament",
    };

    /// <summary>Reads a notification from <see cref="ToArray"/> data (a database notification's Data, or a broadcast).</summary>
    public static Notification FromArray(JsonElement data)
    {
        string? Text(string key) => data.ValueKind == JsonValueKind.Object && data.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        var notification = new Notification { TitleText = Text("title") ?? Text("message") ?? Text("subject"), BodyText = Text("body") ?? Text("text") };
        if (Text("id") is { } id && System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,64}$")) notification.IdValue = id;
        if (Text("status") is "success" or "danger" or "warning" or "info") notification.StatusName = Text("status");
        notification.IconName = Text("icon") is { } icon && System.Text.RegularExpressions.Regex.IsMatch(icon, "^[a-z0-9:.-]{1,80}$") ? icon : null;
        notification.IconColorName = Text("iconColor") is { } ic && IsColor(ic) ? ic : null;
        notification.ColorName = Text("color") is { } c && IsColor(c) ? c : null;
        notification.DurationMilliseconds = data.ValueKind == JsonValueKind.Object && data.TryGetProperty("duration", out var duration) && duration.ValueKind == JsonValueKind.Number ? Math.Max(duration.GetInt32(), 0) : null;
        if (data.ValueKind == JsonValueKind.Object && data.TryGetProperty("actions", out var actions) && actions.ValueKind == JsonValueKind.Array)
            notification.ActionList = actions.EnumerateArray().Select(NotificationAction.FromArray).OfType<NotificationAction>().ToArray();
        return notification;
    }

    static bool IsColor(string color) => System.Text.RegularExpressions.Regex.IsMatch(color, "^[a-z][a-z0-9-]{0,30}$");
    static string SafeColor(string color) => IsColor(color) ? color : throw new ArgumentException("Use a panel color name such as success or primary.", nameof(color));
    static string SafeId(string id) => System.Text.RegularExpressions.Regex.IsMatch(id, "^[A-Za-z0-9_-]{1,64}$") ? id : throw new ArgumentException("Use letters, digits, - and _ in notification IDs.", nameof(id));
}

/// <summary>A link or button in a notification: <c>NotificationAction.Make("view").Label("View post").Url("/admin/posts/1").Button()</c>.</summary>
public sealed class NotificationAction
{
    public string Name { get; private set; } = "";
    public string LabelText { get; private set; } = "";
    public string? UrlValue { get; private set; }
    public bool OpensUrlInNewTab { get; private set; }
    public string? ColorName { get; private set; }
    /// <summary>"link" (default) or "button".</summary>
    public string Display { get; private set; } = "link";
    /// <summary>Marks the database notification as read when clicked.</summary>
    public bool MarksAsRead { get; private set; }
    /// <summary>Closes the toast when clicked.</summary>
    public bool Closes { get; private set; }

    public static NotificationAction Make(string name)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z][a-zA-Z0-9_-]{0,63}$")) throw new ArgumentException("Use a simple action name.", nameof(name));
        return new() { Name = name, LabelText = name.Length > 0 ? char.ToUpperInvariant(name[0]) + name[1..] : name };
    }
    public NotificationAction Label(string label) { LabelText = label; return this; }
    /// <summary>A relative or http(s) URL.</summary>
    public NotificationAction Url(string url, bool openInNewTab = false)
    {
        if (!IsSafeUrl(url)) throw new ArgumentException("Use a relative or http(s) URL.", nameof(url));
        UrlValue = url; OpensUrlInNewTab = openInNewTab; return this;
    }
    public NotificationAction OpenUrlInNewTab(bool value = true) { OpensUrlInNewTab = value; return this; }
    public NotificationAction Color(string color) { ColorName = System.Text.RegularExpressions.Regex.IsMatch(color, "^[a-z][a-z0-9-]{0,30}$") ? color : throw new ArgumentException("Use a panel color name.", nameof(color)); return this; }
    public NotificationAction Button() { Display = "button"; return this; }
    public NotificationAction Link() { Display = "link"; return this; }
    public NotificationAction MarkAsRead(bool value = true) { MarksAsRead = value; return this; }
    public NotificationAction Close(bool value = true) { Closes = value; return this; }

    public static bool IsSafeUrl(string? url) =>
        !string.IsNullOrWhiteSpace(url) && (url.StartsWith('/') && !url.StartsWith("//") && !url.StartsWith("/\\")
            || Uri.TryCreate(url, UriKind.Absolute, out var uri) && uri.Scheme is "http" or "https");

    public Dictionary<string, object?> ToArray() => new()
    {
        ["name"] = Name, ["label"] = LabelText, ["url"] = UrlValue, ["shouldOpenUrlInNewTab"] = OpensUrlInNewTab, ["color"] = ColorName,
        ["view"] = Display, ["shouldMarkAsRead"] = MarksAsRead, ["shouldClose"] = Closes,
    };

    internal static NotificationAction? FromArray(JsonElement data)
    {
        if (data.ValueKind != JsonValueKind.Object) return null;
        string? Text(string key) => data.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.String ? v.GetString() : null;
        bool Flag(string key) => data.TryGetProperty(key, out var v) && v.ValueKind == JsonValueKind.True;
        if (Text("name") is not { } name || !System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z][a-zA-Z0-9_-]{0,63}$")) return null;
        var action = new NotificationAction { Name = name, LabelText = Text("label") ?? name, OpensUrlInNewTab = Flag("shouldOpenUrlInNewTab"), MarksAsRead = Flag("shouldMarkAsRead"), Closes = Flag("shouldClose") };
        if (Text("url") is { } url && IsSafeUrl(url)) action.UrlValue = url;
        if (Text("color") is { } color && System.Text.RegularExpressions.Regex.IsMatch(color, "^[a-z][a-z0-9-]{0,30}$")) action.ColorName = color;
        if (Text("view") is "button" or "link") action.Display = Text("view")!;
        return action;
    }
}

/// <summary>The framework notification that carries a panel <see cref="Notification"/> over the database and broadcast channels.</summary>
public sealed class PanelDatabaseNotification : global::DotBlaze.Notification
{
    readonly Notification notification;
    readonly bool refresh;
    public PanelDatabaseNotification(Notification notification, bool refresh = false) { this.notification = notification; this.refresh = refresh; }
    public override string[] Via(object notifiable) => ["database", "broadcast"];
    public override string DatabaseType => refresh ? "DatabaseNotificationsSent" : "FilamentNotification";
    public override object ToArray(object notifiable) => refresh ? new Dictionary<string, object?> { ["format"] = "filament", ["refresh"] = true } : notification.ToArray();
}
