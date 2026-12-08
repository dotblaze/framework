using System.Globalization;
using System.Text.Encodings.Web;
using DotBlaze.Forms.Components;
using Microsoft.AspNetCore.Html;

namespace DotBlaze.Panel;

/// <summary>
/// Building blocks of form field views: the Filament-style field wrapper (label row, hint, helper text, error),
/// the input wrapper with prefix and suffix affixes, and controls carrying the field's common attributes
/// (id, name, required, disabled, readonly, placeholder, ARIA, the live:model binding and ExtraInputAttributes).
/// Custom field views use them too: <c>@PanelFields.FieldStart(Model) @PanelFields.Control(Model, "input") @PanelFields.FieldEnd(Model)</c>.
/// </summary>
public static class PanelFields
{
    public static Field Field(this ComponentView view) => (Field)view.Component;

    /// <summary>The live:model directive for the field: live:model, live:model.live(.debounce.Nms) or live:model.blur.</summary>
    public static string ModelDirective(Field field) =>
        field.IsLiveOnBlur ? "live:model.blur" : field.IsLive ? (field.LiveDebounce is int ms ? $"live:model.live.debounce.{ms}ms" : "live:model.live") : "live:model";

    /// <summary>Whether the field is inside a repeater or builder item (string state).</summary>
    public static bool InItem(ComponentView view) => view.Schema.StatePath?.StartsWith("RepeaterData.", StringComparison.Ordinal) == true
        || view.Schema.StatePath?.StartsWith("Components.", StringComparison.Ordinal) == true;

    public static string DescribedBy(ComponentView view)
    {
        var ids = new List<string>();
        if (view.Error is not null) ids.Add(view.Id + "-error");
        if (view.Field().HelperTextValue is not null) ids.Add(view.Id + "-helper");
        return string.Join(' ', ids);
    }

    /// <summary>
    /// An element with the field's common attributes. bind: false leaves out name and live:model (for controls a script
    /// syncs into a <see cref="State"/> input).
    /// </summary>
    public static HtmlTag Control(ComponentView view, string tag, bool bind = true)
    {
        var field = view.Field();
        var element = new HtmlTag(tag).Attr("id", view.Id);
        if (bind) element.Attr("name", field.Name).Attr(ModelDirective(field), view.StatePath);
        element.Attr("required", field.IsRequired && field.InputType != "checkbox" ? "required" : null)
            .Attr("disabled", field.IsDisabled).Attr("readonly", field.IsReadOnly).Attr("autofocus", field.AutofocusValue)
            .Attr("placeholder", field.PlaceholderText)
            .Attr("aria-invalid", view.Error is null ? null : "true")
            .Attr("aria-describedby", DescribedBy(view) is { Length: > 0 } ids ? ids : null);
        foreach (var (name, value) in field.ExtraInputAttributeValues) element.Attr(name, value);
        return element;
    }

    /// <summary>The hidden input that holds a scripted field's string state (JSON for lists) and carries its live:model binding.</summary>
    public static HtmlTag State(ComponentView view, string? value = null)
    {
        var field = view.Field();
        return new HtmlTag("input").Attr("type", "hidden").Attr("id", view.Id + "-state").Attr("name", field.Name)
            .Attr("value", value ?? view.Value).Attr("data-fi-state", "").Attr(ModelDirective(field), view.StatePath).Attr("disabled", field.IsDisabled);
    }

    /// <summary>The field wrapper's opening markup: the label row (label, required mark, hint) and the content column.</summary>
    public static IHtmlContent FieldStart(ComponentView view, bool labelFor = true, string? extraClass = null)
    {
        var field = view.Field();
        var b = new HtmlContentBuilder();
        b.AppendHtml("<div class=\"fi-fo-field ui-field");
        if (field.IsInlineLabel) b.AppendHtml(" fi-fo-field-inline");
        if (view.Error is not null) b.AppendHtml(" fi-invalid");
        if (field.IsDisabled) b.AppendHtml(" fi-disabled");
        if (extraClass is not null) b.AppendHtml(" ").Append(extraClass);
        b.AppendHtml("\" data-field=\"").Append(field.Name).AppendHtml("\">");
        b.AppendHtml(field.IsLabelHidden && field.HintText is null && field.HintIconName is null ? "<div class=\"fi-fo-field-label-row sr-only\">" : "<div class=\"fi-fo-field-label-row\">");
        b.AppendHtml("<label id=\"").Append(view.Id + "-label").AppendHtml("\"");
        if (labelFor) b.AppendHtml(" for=\"").Append(view.Id).AppendHtml("\"");
        b.AppendHtml(field.IsLabelHidden ? " class=\"fi-fo-field-label ui-label sr-only\">" : " class=\"fi-fo-field-label ui-label\">");
        b.AppendHtml("<span>").Append(field.LabelText).AppendHtml("</span>");
        if (field.IsRequired) b.AppendHtml("<sup class=\"fi-fo-field-label-required-mark\" aria-hidden=\"true\">*</sup>");
        b.AppendHtml("</label>");
        if (field.HintText is not null || field.HintIconName is not null)
        {
            b.AppendHtml("<div class=\"fi-fo-field-label-hint fi-color-").Append(field.HintColorName ?? "gray").AppendHtml("\"");
            if (field.HintIconTooltip is not null) b.AppendHtml(" title=\"").Append(field.HintIconTooltip).AppendHtml("\"");
            b.AppendHtml(">");
            if (field.HintText is not null) b.AppendHtml("<span>").Append(field.HintText).AppendHtml("</span>");
            if (field.HintIconName is not null) b.AppendHtml(PanelIcons.Svg(field.HintIconName, "fi-icon-sm"));
            if (field.HintIconTooltip is not null) b.AppendHtml("<span class=\"sr-only\">").Append(field.HintIconTooltip).AppendHtml("</span>");
            b.AppendHtml("</div>");
        }
        return b.AppendHtml("</div><div class=\"fi-fo-field-content\">");
    }

    /// <summary>The field wrapper's closing markup: the error, the helper text and the closing tags.</summary>
    public static IHtmlContent FieldEnd(ComponentView view)
    {
        var field = view.Field();
        var b = new HtmlContentBuilder();
        if (view.Error is not null) b.AppendHtml("<p id=\"").Append(view.Id + "-error").AppendHtml("\" class=\"fi-fo-field-error ui-error\" role=\"alert\">").Append(view.Error).AppendHtml("</p>");
        if (field.HelperTextValue is not null) b.AppendHtml("<p id=\"").Append(view.Id + "-helper").AppendHtml("\" class=\"fi-fo-field-hint fi-fo-field-helper-text\">").Append(field.HelperTextValue).AppendHtml("</p>");
        return b.AppendHtml("</div></div>");
    }

    /// <summary>The input wrapper (ring, background) with the field's prefix and suffix around the given control.</summary>
    public static IHtmlContent Affixed(ComponentView view, IHtmlContent control, IHtmlContent? suffixExtra = null, string? extraClass = null)
    {
        var field = view.Field();
        var b = new HtmlContentBuilder().AppendHtml("<div class=\"fi-input-wrp");
        if (field.IsDisabled) b.AppendHtml(" fi-disabled");
        if (field.IsReadOnly) b.AppendHtml(" fi-readonly");
        if (view.Error is not null) b.AppendHtml(" fi-invalid");
        if (extraClass is not null) b.AppendHtml(" ").Append(extraClass);
        b.AppendHtml("\">");
        if (field.PrefixText is not null || field.PrefixIconName is not null)
        {
            b.AppendHtml(field.PrefixText is null ? "<div class=\"fi-input-wrp-prefix fi-input-wrp-prefix-icon\">" : "<div class=\"fi-input-wrp-prefix\">");
            if (field.PrefixIconName is not null) b.AppendHtml(PanelIcons.Svg(field.PrefixIconName, "fi-icon fi-input-wrp-icon"));
            if (field.PrefixText is not null) b.AppendHtml("<span class=\"fi-input-wrp-label\">").Append(field.PrefixText).AppendHtml("</span>");
            b.AppendHtml("</div>");
        }
        b.AppendHtml("<div class=\"fi-input-wrp-content\">").AppendHtml(control).AppendHtml("</div>");
        if (field.SuffixText is not null || field.SuffixIconName is not null || suffixExtra is not null)
        {
            b.AppendHtml(field.SuffixText is null && suffixExtra is null ? "<div class=\"fi-input-wrp-suffix fi-input-wrp-suffix-icon\">" : "<div class=\"fi-input-wrp-suffix\">");
            if (suffixExtra is not null) b.AppendHtml(suffixExtra);
            if (field.SuffixText is not null) b.AppendHtml("<span class=\"fi-input-wrp-label\">").Append(field.SuffixText).AppendHtml("</span>");
            if (field.SuffixIconName is not null) b.AppendHtml(PanelIcons.Svg(field.SuffixIconName, "fi-icon fi-input-wrp-icon"));
            b.AppendHtml("</div>");
        }
        return b.AppendHtml("</div>");
    }

    /// <summary>Renders a value as a JSON attribute payload.</summary>
    public static string Json(object? value) => System.Text.Json.JsonSerializer.Serialize(value);
    public static string Number(decimal? value) => value?.ToString(CultureInfo.InvariantCulture) ?? "";
}

/// <summary>A small HTML element builder: attributes are encoded, null or false attributes are left out.</summary>
public sealed class HtmlTag(string name) : IHtmlContent
{
    static readonly HashSet<string> VoidElements = ["input", "br", "hr", "img", "meta", "link", "source"];
    readonly List<(string Name, string Value)> attributes = [];
    readonly HtmlContentBuilder content = new();
    public HtmlTag Attr(string attribute, object? value)
    {
        if (value is null or false) return this;
        var text = value switch { true => attribute, IFormattable f => f.ToString(null, CultureInfo.InvariantCulture), _ => value.ToString() ?? "" };
        attributes.RemoveAll(a => a.Name == attribute);
        attributes.Add((attribute, text));
        return this;
    }
    public HtmlTag Class(string? classes)
    {
        if (string.IsNullOrWhiteSpace(classes)) return this;
        var existing = attributes.FirstOrDefault(a => a.Name == "class").Value;
        return Attr("class", existing is null ? classes : existing + " " + classes);
    }
    public HtmlTag Text(string? text) { if (text is not null) content.Append(text); return this; }
    public HtmlTag Html(IHtmlContent? html) { if (html is not null) content.AppendHtml(html); return this; }
    public void WriteTo(TextWriter writer, HtmlEncoder encoder)
    {
        writer.Write('<'); writer.Write(name);
        foreach (var (attribute, value) in attributes)
        {
            writer.Write(' '); writer.Write(attribute); writer.Write("=\"");
            encoder.Encode(writer, value); writer.Write('"');
        }
        writer.Write('>');
        if (VoidElements.Contains(name)) return;
        content.WriteTo(writer, encoder);
        writer.Write("</"); writer.Write(name); writer.Write('>');
    }
}
