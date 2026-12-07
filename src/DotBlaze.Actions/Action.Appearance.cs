namespace DotBlaze.Actions;

public partial class Action
{
    public string? IconName { get; internal set; }
    /// <summary>"before" or "after" the label.</summary>
    public string IconPosition { get; internal set; } = "before";
    /// <summary>A panel color name: primary, gray, danger, success, warning, info or a custom one.</summary>
    public string? ColorName { get; internal set; }
    /// <summary>How the trigger renders: button, link, icon-button or badge. Null lets the context decide (links in table rows, buttons in headers).</summary>
    public string? Display { get; internal set; }
    /// <summary>xs, sm, md, lg or xl.</summary>
    public string Size { get; internal set; } = "md";
    public bool IsOutlined { get; internal set; }
    public bool IsLabelHidden { get; internal set; }
    public string? TooltipText { get; internal set; }
    public string? BadgeText { get; internal set; }
    public string? BadgeColorName { get; internal set; }
    public string? ModalHeadingText { get; internal set; }
    public string? ModalDescriptionText { get; internal set; }
    public string? ModalIconName { get; internal set; }
    public string? ModalIconColorName { get; internal set; }
    /// <summary>xs, sm, md, lg, xl, 2xl … 7xl or screen.</summary>
    public string? ModalWidthValue { get; internal set; }
    public bool IsSlideOver { get; internal set; }
    public string? ModalSubmitLabel { get; internal set; }
    public string? ModalCancelLabel { get; internal set; }
    public bool HasModalCancel { get; internal set; } = true;
    public Func<object?, string?>? UrlResolver { get; internal set; }
    public bool OpensUrlInNewTab { get; internal set; }
    public Func<object?, bool>? HiddenWhen { get; internal set; }
    public string? SuccessNotificationTitle { get; internal set; }
    public string? ExtraClasses { get; internal set; }
    /// <summary>True when the action shows a modal before running (confirmation or a form).</summary>
    public bool HasModal => ConfirmationRequired || FormSchema.Items.Count > 0 || Kind is "import" or "export";
    public bool IsVisibleFor(object? record) => HiddenWhen is null || !HiddenWhen(record);
    public string ModalHeading => ModalHeadingText ?? LabelText;
}

/// <summary>Fluent appearance options for actions; each returns the action's own type.</summary>
public static class ActionExtensions
{
    public static T Icon<T>(this T action, string icon, string position = "before") where T : Action
    {
        if (position is not ("before" or "after")) throw new ArgumentException("Use before or after.", nameof(position));
        action.IconName = icon; action.IconPosition = position; return action;
    }
    public static T Color<T>(this T action, string color) where T : Action { Name(color); action.ColorName = color; return action; }
    public static T Button<T>(this T action) where T : Action { action.Display = "button"; return action; }
    public static T Link<T>(this T action) where T : Action { action.Display = "link"; return action; }
    public static T IconButton<T>(this T action) where T : Action { action.Display = "icon-button"; return action; }
    public static T Badge<T>(this T action) where T : Action { action.Display = "badge"; return action; }
    public static T Size<T>(this T action, string size) where T : Action
    {
        if (size is not ("xs" or "sm" or "md" or "lg" or "xl")) throw new ArgumentException("Use xs, sm, md, lg or xl.", nameof(size));
        action.Size = size; return action;
    }
    public static T Outlined<T>(this T action, bool outlined = true) where T : Action { action.IsOutlined = outlined; return action; }
    public static T HiddenLabel<T>(this T action, bool hidden = true) where T : Action { action.IsLabelHidden = hidden; return action; }
    public static T Tooltip<T>(this T action, string text) where T : Action { action.TooltipText = text; return action; }
    public static T CountBadge<T>(this T action, string text, string? color = null) where T : Action { action.BadgeText = text; action.BadgeColorName = color; return action; }
    public static T ModalHeading<T>(this T action, string heading) where T : Action { action.ModalHeadingText = heading; return action; }
    public static T ModalDescription<T>(this T action, string description) where T : Action { action.ModalDescriptionText = description; return action; }
    public static T ModalIcon<T>(this T action, string icon, string? color = null) where T : Action { action.ModalIconName = icon; action.ModalIconColorName = color; return action; }
    public static T ModalWidth<T>(this T action, string width) where T : Action
    {
        if (width is not ("xs" or "sm" or "md" or "lg" or "xl" or "2xl" or "3xl" or "4xl" or "5xl" or "6xl" or "7xl" or "screen")) throw new ArgumentException("Use xs … 7xl or screen.", nameof(width));
        action.ModalWidthValue = width; return action;
    }
    public static T SlideOver<T>(this T action, bool slideOver = true) where T : Action { action.IsSlideOver = slideOver; return action; }
    public static T ModalSubmitActionLabel<T>(this T action, string label) where T : Action { action.ModalSubmitLabel = label; return action; }
    public static T ModalCancelActionLabel<T>(this T action, string label) where T : Action { action.ModalCancelLabel = label; return action; }
    public static T ModalCancelAction<T>(this T action, bool enabled) where T : Action { action.HasModalCancel = enabled; return action; }
    /// <summary>Makes the action a link. The callback receives the record (null for header actions).</summary>
    public static T Url<T>(this T action, Func<object?, string?> url, bool openInNewTab = false) where T : Action { action.UrlResolver = url; action.OpensUrlInNewTab = openInNewTab; return action; }
    public static T Url<T>(this T action, string url, bool openInNewTab = false) where T : Action => action.Url(_ => url, openInNewTab);
    public static T Hidden<T>(this T action, Func<object?, bool> hidden) where T : Action { action.HiddenWhen = hidden; return action; }
    public static T Visible<T>(this T action, Func<object?, bool> visible) where T : Action { action.HiddenWhen = record => !visible(record); return action; }
    public static T SuccessNotificationTitle<T>(this T action, string title) where T : Action { action.SuccessNotificationTitle = title; return action; }
    public static T ExtraClasses<T>(this T action, string classes) where T : Action
    {
        if (classes.IndexOfAny(['"', '<', '>']) >= 0) throw new ArgumentException("Use plain class names.", nameof(classes));
        action.ExtraClasses = classes; return action;
    }
    static void Name(string color)
    {
        if (!System.Text.RegularExpressions.Regex.IsMatch(color, "^[a-z][a-z0-9-]*$")) throw new ArgumentException("Use a panel color name such as primary or danger.", nameof(color));
    }
}
