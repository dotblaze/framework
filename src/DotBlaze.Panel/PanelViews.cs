using System.Collections.Concurrent;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Razor;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

/// <summary>
/// Finds and renders the view of a schema component, table column, table filter or widget.
/// A custom view set on the object wins; otherwise the panel looks for /Views/Panel/{Folder}/{TypeName}.cshtml,
/// then the views of its base types, so a subclass of TextInput renders like a TextInput until it gets its own view.
/// </summary>
public static class PanelViews
{
    static readonly ConcurrentDictionary<(string Folder, Type Type), string> Cache = new();

    public static string Resolve(IHtmlHelper html, string folder, Type type, string? viewName = null)
    {
        return Cache.GetOrAdd((folder, type), key =>
        {
            var engine = html.ViewContext.HttpContext.RequestServices.GetRequiredService<IRazorViewEngine>();
            var names = new List<string>();
            if (viewName is not null) names.Add(viewName);
            for (var current = key.Type; current is not null && current != typeof(object); current = current.BaseType) names.Add(current.Name.Split('`')[0]);
            foreach (var name in names.Distinct())
            {
                var path = $"/Views/Panel/{key.Folder}/{name}.cshtml";
                if (engine.GetView(null, path, isMainPage: false).Success) return path;
            }
            throw new InvalidOperationException($"No panel view for {key.Type.Name} in /Views/Panel/{key.Folder}. Give it a custom view with .View(\"...\").");
        });
    }

    /// <summary>Renders one schema component.</summary>
    public static Task<IHtmlContent> Component(IHtmlHelper html, Schemas.Component component, SchemaView schema) =>
        html.PartialAsync(component.ViewPath ?? Resolve(html, "Components", component.GetType(), component.ViewName), new ComponentView(component, schema));

    /// <summary>Renders a list of schema components into the current grid.</summary>
    public static Task<IHtmlContent> Schema(IHtmlHelper html, SchemaView schema) => html.PartialAsync("/Views/Panel/Fields.cshtml", schema);

    public static Task<IHtmlContent> Cell(IHtmlHelper html, CellView cell) =>
        html.PartialAsync(cell.Column.ViewPath ?? Resolve(html, "Columns", cell.Column.GetType(), cell.Column.ViewName), cell);

    public static Task<IHtmlContent> Filter(IHtmlHelper html, FilterView filter) =>
        html.PartialAsync(filter.Filter.ViewPath ?? Resolve(html, "Filters", filter.Filter.GetType(), filter.Filter.ViewName), filter);

    public static Task<IHtmlContent> Widget(IHtmlHelper html, Widgets.Widget widget) =>
        html.PartialAsync(widget.View ?? Resolve(html, "Widgets", widget.GetType(), widget.ViewName), widget);

    /// <summary>The inline grid placement style for a component (column span and start), capped to the grid's columns.</summary>
    public static string? GridStyle(Schemas.Component component, int columns)
    {
        var span = component.ColumnSpanValue switch { 0 => "grid-column:1/-1;", int n when n > 1 => $"grid-column:span {Math.Min(n, columns)} / span {Math.Min(n, columns)};", _ => "" };
        var start = component.ColumnStartValue is int s && s <= columns ? $"grid-column-start:{s};" : "";
        return span.Length + start.Length == 0 ? null : span + start;
    }

    /// <summary>The opening tag of the grid cell a component renders in, with its span, extra classes and extra attributes.</summary>
    public static IHtmlContent ComponentStart(Schemas.Component component, int columns)
    {
        var builder = new HtmlContentBuilder().AppendHtml("<div class=\"fi-sc-component");
        if (component.ExtraClasses is { } classes) builder.AppendHtml(" ").Append(classes);
        builder.AppendHtml("\"");
        if (GridStyle(component, columns) is { } style) builder.AppendHtml(" style=\"").Append(style).AppendHtml("\"");
        return builder.AppendHtml(Attributes(component.ExtraAttributeValues)).AppendHtml(">");
    }

    /// <summary>The field wrapper's opening markup: the wrapper div and the label.</summary>
    public static IHtmlContent FieldStart(ComponentView view)
    {
        var field = (Forms.Components.Field)view.Component;
        var builder = new HtmlContentBuilder().AppendHtml(view.Error is null ? "<div class=\"fi-fo-field ui-field\">" : "<div class=\"fi-fo-field ui-field fi-invalid\">");
        builder.AppendHtml("<label for=\"").Append(view.Id).AppendHtml("\" class=\"fi-fo-field-label ui-label\"><span>").Append(field.LabelText).AppendHtml("</span>");
        if (field.IsRequired) builder.AppendHtml("<sup aria-hidden=\"true\">*</sup>");
        return builder.AppendHtml("</label>");
    }

    /// <summary>The field wrapper's closing markup: helper text, the error and the closing div.</summary>
    public static IHtmlContent FieldEnd(ComponentView view)
    {
        var field = (Forms.Components.Field)view.Component;
        var builder = new HtmlContentBuilder();
        if (field.HelperTextValue is not null) builder.AppendHtml("<p class=\"fi-fo-field-hint\">").Append(field.HelperTextValue).AppendHtml("</p>");
        if (view.Error is not null) builder.AppendHtml("<p id=\"").Append(view.Id + "-error").AppendHtml("\" class=\"fi-fo-field-error ui-error\" role=\"alert\">").Append(view.Error).AppendHtml("</p>");
        return builder.AppendHtml("</div>");
    }

    /// <summary>The ExtraAttributes of a component as HTML.</summary>
    public static IHtmlContent Attributes(IReadOnlyDictionary<string, string> attributes)
    {
        var builder = new HtmlContentBuilder();
        foreach (var (name, value) in attributes) builder.AppendHtml(" " + name + "=\"").Append(value).AppendHtml("\"");
        return builder;
    }
}
