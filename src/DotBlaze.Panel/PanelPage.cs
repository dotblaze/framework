using Microsoft.AspNetCore.Mvc;

namespace DotBlaze.Panel;

/// <summary>URL and live-call helpers shared by the resource page views.</summary>
public static class PanelPage
{
    /// <summary>The URL of a page of the current resource (list, create, edit, view, delete).</summary>
    public static string PageUrl(this IUrlHelper url, PanelView view, string operation, string? id = null) =>
        url.Content("~" + view.Options.ResourceUrl(view.Resource!, operation, id));

    /// <summary>The list URL with the current search, sort and filters, for the given page.</summary>
    public static string ListUrl(this IUrlHelper url, PanelView view, int page, string sort, bool descending) =>
        url.PageUrl(view, "list") + "?search=" + Uri.EscapeDataString(view.Search) + "&sort=" + Uri.EscapeDataString(sort) + "&direction=" + (descending ? "desc" : "asc") + "&page=" + page
        + string.Concat(view.FilterValues.Select(f => "&filter." + Uri.EscapeDataString(f.Key) + "=" + Uri.EscapeDataString(f.Value)));

    /// <summary>A live:click expression calling a component method with JSON-encoded arguments.</summary>
    public static string Call(string method, params object?[] args) =>
        method + "(" + string.Join(",", args.Select(a => System.Text.Json.JsonSerializer.Serialize(a))) + ")";
}

/// <summary>The model of the record actions view: the page, the row and whether the page is live.</summary>
public sealed record RecordActionsView(PanelView Page, ResourceRow Row);
