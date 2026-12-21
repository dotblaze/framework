using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.Mvc.Rendering;
using PanelAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel;

/// <summary>Where an action trigger renders: a table row, the page header or the table's bulk toolbar.</summary>
public sealed record ActionTriggerContext(PanelView Page, IUrlHelper Url, string Placement, object? Record = null, string? RecordId = null)
{
    public bool Live => Page.LiveComponent is not null;
    /// <summary>The display used when the action does not set one: links in table rows, buttons elsewhere.</summary>
    public string DefaultDisplay => Placement == "row" ? "link" : "button";
}

/// <summary>
/// Renders action triggers the way Filament does: buttons, links, icon buttons and badges in the action's color, URL and page
/// links, live MountAction buttons, and ActionGroup dropdowns. Built in C# because attributes are dynamic (extra attributes,
/// key bindings); every value goes through TagBuilder encoding.
/// </summary>
public static class PanelActions
{
    /// <summary>Renders the actions (groups as dropdowns).</summary>
    public static IHtmlContent RenderAll(ActionTriggerContext context, IEnumerable<PanelAction> actions)
    {
        var builder = new HtmlContentBuilder();
        foreach (var action in actions) builder.AppendHtml(Render(context, action));
        return builder;
    }

    /// <summary>Renders one action trigger, or a dropdown for an ActionGroup. Renders nothing when the action cannot run here.</summary>
    public static IHtmlContent Render(ActionTriggerContext context, PanelAction action) =>
        Render(action, a => Target(context, a), context.DefaultDisplay);

    /// <summary>Shared trigger markup for Panel and standalone component hosts.</summary>
    public static IHtmlContent Render(PanelAction action, Func<PanelAction, (string? Href, string? Click)> target, string defaultDisplay = "button") => action is Actions.ActionGroup group
        ? Dropdown(target, group)
        : Trigger(target, action, action.Display ?? defaultDisplay, item: false);

    internal static PanelAction ResolveModal(PanelOptions options, Resource resource, PanelAction action) =>
        action.Kind is "create" or "view" or "edit" && !action.OpensInModal && action.UrlResolver is null &&
        !options.Routes.Values.Any(r => r.ResourceType == resource.GetType() && r.Operation == action.Kind)
            ? action.WithModal() : action;

    /// <summary>The href and live:click of an action; both null when it cannot be triggered from this page.</summary>
    public static (string? Href, string? Click) Target(ActionTriggerContext context, PanelAction action)
    {
        var page = context.Page;
        if (action.UrlResolver is { } url) return (SchemaViews.SafeUrl(url(context.Record)), null);
        action = ResolveModal(page.Options, page.Resource!, action);
        if (action.Kind is "create" or "view" or "edit" && !action.OpensInModal)
        {
            var operation = action.Kind;
            var hasPage = page.Options.Routes.Values.Any(r => r.ResourceType == page.Resource!.GetType() && r.Operation == operation);
            return hasPage ? (context.Url.PageUrl(page, operation, operation == "create" ? null : context.RecordId), null) : (null, null);
        }
        var click = !context.Live ? null : action.IsBulk || context.RecordId is null ? PanelPage.Call("MountAction", action.Name) : PanelPage.Call("MountAction", action.Name, context.RecordId);
        // Deleting a record keeps a link to the non-live confirmation page.
        if (action.Kind == "delete" && context.RecordId is not null) return (context.Url.PageUrl(page, "delete", context.RecordId), click);
        return (null, click);
    }

    static string Color(PanelAction action) => action.ColorName ?? (action.Kind is "view" or "import" or "export" ? "gray" : "primary");

    static IHtmlContent Trigger(Func<PanelAction, (string? Href, string? Click)> target, PanelAction action, string display, bool item)
    {
        var (href, click) = target(action);
        if (href is null && click is null) return HtmlString.Empty;
        var tag = new TagBuilder(href is null ? "button" : "a");
        if (href is null) tag.Attributes["type"] = "button";
        else
        {
            tag.Attributes["href"] = href;
            if (action.OpensUrlInNewTab) { tag.Attributes["target"] = "_blank"; tag.Attributes["rel"] = "noopener noreferrer"; }
        }
        if (click is not null) tag.Attributes[href is null ? "live:click" : "live:click.prevent"] = click;
        var color = Color(action);
        var label = action.LabelText;
        var iconOnly = !item && (display == "icon-button" || action.IsLabelHidden);
        var classes = item ? "fi-dropdown-list-item fi-ac-item" : display switch
        {
            "link" => "fi-link fi-ac-action fi-ac-link",
            "icon-button" => "fi-icon-btn fi-ac-action fi-ac-icon-btn",
            "badge" => "fi-badge fi-ac-action fi-ac-badge",
            _ => "fi-btn fi-ac-action fi-ac-btn"
        };
        classes += " fi-color fi-color-" + color;
        if (!item)
        {
            classes += " fi-size-" + action.Size;
            if (action.IsOutlined) classes += " fi-outlined";
            if (action.LabeledFromBreakpoint is { } breakpoint && !iconOnly) classes += " fi-ac-labeled-from-" + breakpoint;
            // Keep the original modifier classes so older themes still color the built-in actions.
            if (display == "link" && color is "primary" or "danger") classes += " fi-link-" + color;
        }
        if (action.ExtraClasses is { } extra) classes += " " + extra;
        tag.Attributes["class"] = classes;
        if (item) tag.Attributes["role"] = "menuitem";
        if (iconOnly || action.LabeledFromBreakpoint is not null) tag.Attributes["aria-label"] = label;
        if (action.TooltipText is { } tooltip) tag.Attributes["title"] = tooltip;
        else if (iconOnly) tag.Attributes["title"] = label;
        if (action.KeyBindingList.Count > 0) tag.Attributes["data-fi-keybindings"] = string.Join(' ', action.KeyBindingList);
        tag.Attributes["data-fi-action"] = action.Name;
        foreach (var (name, value) in action.ExtraAttributeValues) tag.Attributes[name] = value;

        var icon = action.IconName ?? (iconOnly ? "heroicon-m-ellipsis-horizontal" : null);
        var iconHtml = icon is null ? null : PanelIcons.Svg(icon, item ? "fi-icon fi-dropdown-list-item-icon" : "fi-icon fi-ac-icon");
        if (iconHtml is not null && (action.IconPosition == "before" || iconOnly)) tag.InnerHtml.AppendHtml(iconHtml);
        if (!iconOnly)
        {
            var span = new TagBuilder("span");
            span.AddCssClass(item ? "fi-dropdown-list-item-label" : "fi-ac-label");
            span.InnerHtml.Append(label);
            tag.InnerHtml.AppendHtml(span);
        }
        if (iconHtml is not null && action.IconPosition == "after" && !iconOnly) tag.InnerHtml.AppendHtml(iconHtml);
        if (action.BadgeText is { } badge)
        {
            var count = new TagBuilder("span");
            count.Attributes["class"] = "fi-ac-count fi-color fi-color-" + (action.BadgeColorName ?? "primary");
            count.InnerHtml.Append(badge);
            tag.InnerHtml.AppendHtml(count);
        }
        return tag;
    }

    static IHtmlContent Dropdown(Func<PanelAction, (string? Href, string? Click)> target, Actions.ActionGroup group)
    {
        var items = new HtmlContentBuilder();
        var any = false;
        foreach (var action in group.Actions)
        {
            var (href, click) = target(action);
            if (href is null && click is null) continue;
            items.AppendHtml(Trigger(target, action, "item", item: true));
            any = true;
        }
        if (!any) return HtmlString.Empty;
        var wrapper = new TagBuilder("div");
        wrapper.Attributes["class"] = "fi-dropdown fi-ac-group" + (group.ExtraClasses is { } extra ? " " + extra : "");
        wrapper.Attributes["data-fi-dropdown"] = "";
        wrapper.Attributes["data-placement"] = group.Placement;

        var display = group.Display ?? "icon-button";
        var iconOnly = display == "icon-button" || group.IsLabelHidden;
        var trigger = new TagBuilder("button");
        trigger.Attributes["type"] = "button";
        trigger.Attributes["class"] = (display switch
        {
            "link" => "fi-link fi-ac-action fi-ac-link",
            "icon-button" => "fi-icon-btn fi-ac-action fi-ac-icon-btn",
            "badge" => "fi-badge fi-ac-action fi-ac-badge",
            _ => "fi-btn fi-ac-action fi-ac-btn"
        }) + " fi-color fi-color-" + (group.ColorName ?? "gray") + " fi-size-" + group.Size + " fi-dropdown-trigger" + (group.IsOutlined ? " fi-outlined" : "");
        trigger.Attributes["aria-haspopup"] = "menu";
        trigger.Attributes["aria-expanded"] = "false";
        trigger.Attributes["live:ignore.self"] = "";
        if (iconOnly) { trigger.Attributes["aria-label"] = group.LabelText; trigger.Attributes["title"] = group.TooltipText ?? group.LabelText; }
        else if (group.TooltipText is { } tooltip) trigger.Attributes["title"] = tooltip;
        var icon = group.IconName is null ? null : PanelIcons.Svg(group.IconName, "fi-icon fi-ac-icon");
        if (icon is not null && (iconOnly || group.IconPosition == "before")) trigger.InnerHtml.AppendHtml(icon);
        if (!iconOnly) { var span = new TagBuilder("span"); span.AddCssClass("fi-ac-label"); span.InnerHtml.Append(group.LabelText); trigger.InnerHtml.AppendHtml(span); }
        if (icon is not null && !iconOnly && group.IconPosition == "after") trigger.InnerHtml.AppendHtml(icon);
        if (group.BadgeText is { } badge)
        {
            var count = new TagBuilder("span");
            count.Attributes["class"] = "fi-ac-count fi-color fi-color-" + (group.BadgeColorName ?? "primary");
            count.InnerHtml.Append(badge);
            trigger.InnerHtml.AppendHtml(count);
        }
        var panel = new TagBuilder("div");
        panel.Attributes["class"] = "fi-dropdown-panel";
        panel.Attributes["role"] = "menu";
        panel.Attributes["aria-label"] = group.LabelText;
        panel.Attributes["hidden"] = "";
        // Keep the open state (hidden, position) when a live re-render morphs the page.
        panel.Attributes["live:ignore.self"] = "";
        var list = new TagBuilder("div");
        list.AddCssClass("fi-dropdown-list");
        list.InnerHtml.AppendHtml(items);
        panel.InnerHtml.AppendHtml(list);
        wrapper.InnerHtml.AppendHtml(trigger);
        wrapper.InnerHtml.AppendHtml(panel);
        return wrapper;
    }

    /// <summary>The header actions of the page, authorized for the page's record (edit/view) or none (list).</summary>
    public static async Task<IReadOnlyList<PanelAction>> HeaderActions(PanelView page)
    {
        var resource = page.Resource!;
        var candidates = page.HeaderActions.Concat(page.Mode == "list" ? resource.ToolbarActions.Where(a => !a.IsBulk && a.Kind is "import" or "export") : [])
            .DistinctBy(a => a.Name).ToList();
        if (page.Mode is not ("list" or "edit" or "view")) return [];
        return await resource.AllowedActionsFor(candidates, page.Mode == "list" ? null : page.RecordId);
    }

    /// <summary>The bulk actions of the table, in order: ungrouped actions and groups (rebuilt from each action's Group).</summary>
    public static async Task<IReadOnlyList<PanelAction>> BulkActions(PanelView page)
    {
        var resource = page.Resource!;
        var result = new List<PanelAction>();
        var seen = new HashSet<Actions.ActionGroup>();
        foreach (var action in resource.ToolbarActions.Where(a => a.IsBulk))
        {
            if (action is Actions.ActionGroup group) { if (seen.Add(group)) result.Add(group); }
            else if (action.Group is { } parent) { if (seen.Add(parent)) result.Add(parent); }
            else result.Add(action);
        }
        return await resource.AllowedActions(result, null);
    }

    /// <summary>The modal heading: the configured one, or Filament's wording for prebuilt actions ("Delete post").</summary>
    public static string ModalHeading(PanelAction action, Resource resource)
    {
        if (action.ModalHeadingText is { } heading) return heading;
        var one = resource.ModelLabel.ToLowerInvariant();
        var many = resource.Label.ToLowerInvariant();
        return action.Kind switch
        {
            "delete" => "Delete " + one, "force-delete" => "Force delete " + one, "restore" => "Restore " + one, "replicate" => "Replicate " + one,
            "create" => "Create " + one, "edit" => "Edit " + one, "view" => "View " + one,
            "delete-bulk" => "Delete selected " + many, "force-delete-bulk" => "Force delete selected " + many, "restore-bulk" => "Restore selected " + many,
            "import" => "Import " + many, "export" => "Export " + many, "export-bulk" => "Export selected " + many,
            _ => action.LabelText
        };
    }
    public static string? ModalDescription(PanelAction action) => action.ModalDescriptionText ?? (action.IsConfirmationModal ? "Are you sure you would like to do this?" : null);
    public static string? ModalIcon(PanelAction action) => action.ModalIconName ?? (!action.IsConfirmationModal ? null : action.Kind switch
    {
        "delete" or "delete-bulk" or "force-delete" or "force-delete-bulk" => "heroicon-o-trash",
        "restore" or "restore-bulk" => "heroicon-o-arrow-uturn-left",
        "replicate" => "heroicon-o-square-2-stack",
        _ => action.IconName is { } icon ? OutlineIcon(icon) : "heroicon-o-exclamation-triangle"
    });
    static string OutlineIcon(string icon) => icon.StartsWith("heroicon-m-") || icon.StartsWith("heroicon-s-") ? "heroicon-o-" + icon[11..] : icon;
    public static string ModalIconColor(PanelAction action) => action.ModalIconColorName ?? SubmitColor(action);
    /// <summary>The submit button color: the action's color, primary for gray actions.</summary>
    public static string SubmitColor(PanelAction action) => action.ColorName is { } color && color != "gray" ? color : "primary";
    public static string SubmitLabel(PanelAction action) => action.ModalSubmitLabel ?? action.Kind switch { "create" => "Create", "edit" => "Save changes", _ => "Confirm" };
    public static string CancelLabel(PanelAction action) => action.ModalCancelLabel ?? (action.Kind == "view" ? "Close" : "Cancel");
    public static string FooterAlignment(PanelAction action) => action.ModalFooterAlignment ?? (action.IsConfirmationModal ? "center" : "start");
}
