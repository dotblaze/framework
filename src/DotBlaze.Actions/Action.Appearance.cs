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
    /// <summary>Extra HTML attributes on the trigger (names are validated; values are escaped).</summary>
    public Dictionary<string, string> ExtraAttributeValues { get; } = new(StringComparer.Ordinal);
    /// <summary>Shows the label from this breakpoint up (sm, md, lg, xl, 2xl); an icon button below it.</summary>
    public string? LabeledFromBreakpoint { get; internal set; }
    /// <summary>Keyboard shortcuts that click the trigger, e.g. "mod+s" or "ctrl+shift+p".</summary>
    public IReadOnlyList<string> KeyBindingList { get; internal set; } = [];
    /// <summary>A view rendered in the modal content (its model is the panel's ActionModalView).</summary>
    public string? ModalContentView { get; internal set; }
    /// <summary>A view rendered under the modal form, above the footer.</summary>
    public string? ModalContentFooterView { get; internal set; }
    /// <summary>start, center or end. Null: center for confirmation modals, start otherwise.</summary>
    public string? ModalFooterAlignment { get; internal set; }
    /// <summary>Null: modals close when clicking the backdrop.</summary>
    public bool? ClosesModalByClickingAway { get; internal set; }
    public bool HasModalSubmit { get; internal set; } = true;
    public bool IsModalHidden { get; internal set; }
    public string? FailureNotificationTitle { get; internal set; }
    public string? SuccessNotificationBody { get; internal set; }
    /// <summary>Where to go after the action succeeds; the callback receives the record (or the replica, for ReplicateAction).</summary>
    public Func<object?, string?>? SuccessRedirectResolver { get; internal set; }
    /// <summary>True when the action shows a modal before running (confirmation or a form).</summary>
    public bool HasModal => !IsModalHidden && (ConfirmationRequired || FormSchema.Items.Count > 0 || ModalContentView is not null || Kind is "import" or "export" or "export-bulk" || OpensInModal);
    public bool IsVisibleFor(object? record) => HiddenWhen is null || !HiddenWhen(record);
    public string ModalHeading => ModalHeadingText ?? LabelText;
    /// <summary>The modal width: the configured one, md for confirmations, xl for transfers, 4xl for forms.</summary>
    public string ModalWidth => ModalWidthValue ?? (Kind is "import" or "export" or "export-bulk" ? "xl" : IsConfirmationModal ? "md" : "4xl");
    /// <summary>A centered confirmation modal: confirmation required and nothing else to show.</summary>
    public bool IsConfirmationModal => ConfirmationRequired && FormSchema.Items.Count == 0 && ModalContentView is null && !OpensInModal && Kind is not ("import" or "export" or "export-bulk");
}

/// <summary>Fluent appearance options for actions; each returns the action's own type.</summary>
public static partial class ActionExtensions
{
    public static T Icon<T>(this T action, string icon, string position = "before") where T : Action
    {
        if (position is not ("before" or "after")) throw new ArgumentException("Use before or after.", nameof(position));
        action.IconName = icon; action.IconPosition = position; return action;
    }
    public static T Color<T>(this T action, string color) where T : Action { Name(color); action.ColorName = color; return action; }
    public static T Button<T>(this T action) where T : Action { action.Display = "button"; (action as ActionGroup)?.Customized(); return action; }
    public static T Link<T>(this T action) where T : Action { action.Display = "link"; (action as ActionGroup)?.Customized(); return action; }
    public static T IconButton<T>(this T action) where T : Action { action.Display = "icon-button"; return action; }
    public static T Badge<T>(this T action) where T : Action { action.Display = "badge"; (action as ActionGroup)?.Customized(); return action; }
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
    public static T SuccessNotificationBody<T>(this T action, string body) where T : Action { action.SuccessNotificationBody = body; return action; }
    public static T FailureNotificationTitle<T>(this T action, string title) where T : Action { action.FailureNotificationTitle = title; return action; }
    /// <summary>Redirects after success; for ReplicateAction the callback receives the replica.</summary>
    public static T SuccessRedirectUrl<T>(this T action, Func<object?, string?> url) where T : Action { action.SuccessRedirectResolver = url; return action; }
    public static T SuccessRedirectUrl<T>(this T action, string url) where T : Action => action.SuccessRedirectUrl(_ => url);
    public static T ExtraAttributes<T>(this T action, IReadOnlyDictionary<string, string> attributes) where T : Action
    {
        foreach (var (name, value) in attributes)
        {
            if (!System.Text.RegularExpressions.Regex.IsMatch(name, "^[a-zA-Z_][-a-zA-Z0-9_.]*$") || name.StartsWith("on", StringComparison.OrdinalIgnoreCase) || name is "href" or "style" or "class" or "type" or "target" or "formaction")
                throw new ArgumentException($"The attribute {name} cannot be set on an action.", nameof(attributes));
            action.ExtraAttributeValues[name] = value;
        }
        return action;
    }
    public static T LabeledFrom<T>(this T action, string breakpoint) where T : Action
    {
        if (breakpoint is not ("sm" or "md" or "lg" or "xl" or "2xl")) throw new ArgumentException("Use sm, md, lg, xl or 2xl.", nameof(breakpoint));
        action.LabeledFromBreakpoint = breakpoint; return action;
    }
    public static T KeyBindings<T>(this T action, params string[] bindings) where T : Action
    {
        if (bindings.Any(b => !System.Text.RegularExpressions.Regex.IsMatch(b, "^((mod|ctrl|alt|shift|meta)\\+)*([a-z0-9]|enter|escape|f[0-9]{1,2})$"))) throw new ArgumentException("Use bindings such as mod+s or ctrl+shift+p.", nameof(bindings));
        action.KeyBindingList = bindings; return action;
    }
    /// <summary>Renders a view inside the modal (Filament's modalContent). Its model is the panel's ActionModalView.</summary>
    public static T ModalContent<T>(this T action, string view) where T : Action { ArgumentException.ThrowIfNullOrWhiteSpace(view); action.ModalContentView = view; return action; }
    public static T ModalContentFooter<T>(this T action, string view) where T : Action { ArgumentException.ThrowIfNullOrWhiteSpace(view); action.ModalContentFooterView = view; return action; }
    public static T ModalFooterActionsAlignment<T>(this T action, string alignment) where T : Action
    {
        if (alignment is not ("start" or "center" or "end")) throw new ArgumentException("Use start, center or end.", nameof(alignment));
        action.ModalFooterAlignment = alignment; return action;
    }
    public static T CloseModalByClickingAway<T>(this T action, bool close = true) where T : Action { action.ClosesModalByClickingAway = close; return action; }
    public static T ModalSubmitAction<T>(this T action, bool enabled) where T : Action { action.HasModalSubmit = enabled; return action; }
    /// <summary>Runs the action right away, without its confirmation modal.</summary>
    public static T ModalHidden<T>(this T action, bool hidden = true) where T : Action { action.IsModalHidden = hidden; return action; }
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
