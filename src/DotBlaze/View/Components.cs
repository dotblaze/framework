using System.Net;
using System.Text.Encodings.Web;
using Microsoft.AspNetCore.Html;
using Microsoft.AspNetCore.Mvc.Rendering;
using Microsoft.AspNetCore.Mvc.ViewFeatures;
using Microsoft.AspNetCore.Razor.TagHelpers;

namespace DotBlaze;

/// <summary>
/// The model of an anonymous component view (<c>resources/views/components/*.blade.html</c>), like a Blade component:
/// <c>&lt;x-alert type="error"&gt;Oops&lt;/x-alert&gt;</c> renders <c>components/alert.blade.html</c> with
/// <see cref="Attributes"/> (type="error") and <see cref="Slot"/> ("Oops").
/// </summary>
public sealed class Component(ComponentAttributes attributes, IHtmlContent slot, IReadOnlyDictionary<string, IHtmlContent> slots)
{
    public ComponentAttributes Attributes => attributes;

    /// <summary>The content between the tags (without named slots).</summary>
    public IHtmlContent Slot => slot;

    /// <summary>Named slots: <c>&lt;x-slot:title&gt;...&lt;/x-slot:title&gt;</c> or <c>&lt;x-slot name="title"&gt;</c>.</summary>
    public IReadOnlyDictionary<string, IHtmlContent> Slots => slots;

    public IHtmlContent? this[string slotName] => slots.GetValueOrDefault(slotName);
    public bool HasSlot(string name) => slots.ContainsKey(name);
    /// <summary>Is the default slot empty (only whitespace)?</summary>
    public bool SlotIsEmpty => string.IsNullOrWhiteSpace(Html(slot));

    internal static string Html(IHtmlContent content)
    {
        using var writer = new StringWriter();
        content.WriteTo(writer, HtmlEncoder.Default);
        return writer.ToString();
    }
}

/// <summary>The attributes a component was given; renders as HTML attributes with <c>@Model.Attributes</c>.</summary>
public sealed class ComponentAttributes(IEnumerable<KeyValuePair<string, string?>> values) : IHtmlContent
{
    readonly List<KeyValuePair<string, string?>> values = [.. values];

    public string? Get(string name, string? fallback = null) =>
        values.FirstOrDefault(v => string.Equals(v.Key, name, StringComparison.OrdinalIgnoreCase)) is { Key: not null } v ? v.Value : fallback;

    public bool Has(string name) => values.Any(v => string.Equals(v.Key, name, StringComparison.OrdinalIgnoreCase));

    public IReadOnlyList<KeyValuePair<string, string?>> All => values;

    /// <summary>
    /// Defaults for attributes that were not given; <c>class</c> is combined (defaults first), like Blade's
    /// <c>$attributes-&gt;merge()</c>: <c>@Model.Attributes.Merge(new { @class = "rounded p-4", role = "alert" })</c>.
    /// </summary>
    public ComponentAttributes Merge(object defaults)
    {
        var result = new List<KeyValuePair<string, string?>>();
        foreach (var (key, value) in Support.Naming.ToDictionary(defaults))
        {
            var name = key.Replace('_', '-');
            var given = Get(name);
            result.Add(KeyValuePair.Create(name, name == "class" && given is not null ? $"{value} {given}" : given ?? value?.ToString()));
        }
        result.AddRange(values.Where(v => result.All(r => !string.Equals(r.Key, v.Key, StringComparison.OrdinalIgnoreCase))));
        return new ComponentAttributes(result);
    }

    public ComponentAttributes Only(params string[] names) => new(values.Where(v => names.Contains(v.Key, StringComparer.OrdinalIgnoreCase)));
    public ComponentAttributes Except(params string[] names) => new(values.Where(v => !names.Contains(v.Key, StringComparer.OrdinalIgnoreCase)));

    public void WriteTo(TextWriter writer, HtmlEncoder encoder)
    {
        var first = true;
        foreach (var (name, value) in values)
        {
            if (!first) writer.Write(' ');
            first = false;
            writer.Write(name);
            if (value is null) continue;
            writer.Write("=\"");
            encoder.Encode(writer, value);
            writer.Write('"');
        }
    }

    public override string ToString() => Component.Html(this);
}

/// <summary>Renders package-owned component names without a view. Return null for names the renderer does not own.</summary>
public interface IComponentRenderer
{
    IHtmlContent? Render(string name, ComponentAttributes attributes);
}

/// <summary>
/// Blade-style components (<c>&lt;x-name&gt;</c>, rendering <c>resources/views/components/name.blade.html</c>) and live component
/// tags (<c>&lt;live:counter step="2" /&gt;</c>). Enable with <c>@addTagHelper *, DotBlaze</c> in <c>_ViewImports.blade.html</c>.
/// </summary>
[HtmlTargetElement("*")]
public sealed class ComponentTagHelper(IHtmlHelper html) : TagHelper
{
    const string SlotsKey = "DotBlaze.Component.Slots";

    [ViewContext, HtmlAttributeNotBound]
    public ViewContext ViewContext { get; set; } = null!;

    /// <summary>
    /// <c>attributes="@Model.Attributes"</c> in a component view: write the component's attributes on this element
    /// (Blade's <c>{{ $attributes }}</c>); a class is added to the element's own.
    /// </summary>
    [HtmlAttributeName("attributes")]
    public ComponentAttributes? SpreadAttributes { get; set; }

    public override async Task ProcessAsync(TagHelperContext context, TagHelperOutput output)
    {
        var tag = output.TagName;
        if (tag is null) return;
        RestoreAttributeNames(output);
        if (tag.StartsWith("x-slot", StringComparison.Ordinal)) await Slot(context, output);
        else if (tag.StartsWith("x-", StringComparison.Ordinal)) await Render(context, output, tag[2..]);
        else if (tag.StartsWith("live:", StringComparison.Ordinal)) await RenderLive(output, tag[5..]);
        else
        {
            if (SpreadAttributes is { } spread) Spread(output, spread);
            KeepConditionalAttributes(output);
        }
    }

    async Task Render(TagHelperContext context, TagHelperOutput output, string name)
    {
        var slots = new Dictionary<string, IHtmlContent>(StringComparer.Ordinal);
        context.Items[SlotsKey] = slots;
        var content = await output.GetChildContentAsync();
        KeepConditionalAttributes(output);
        var attributes = new ComponentAttributes(output.Attributes.Select(a => KeyValuePair.Create(a.Name, Value(a))));

        foreach (var renderer in ViewContext.HttpContext.RequestServices.GetServices<IComponentRenderer>())
        {
            if (renderer.Render(name, attributes) is not { } result) continue;
            output.TagName = null;
            output.Attributes.Clear();
            output.Content.SetHtmlContent(result);
            return;
        }

        ((IViewContextAware)html).Contextualize(ViewContext);
        // <x-courier::alert> is the package view "courier::components.alert" (resources/views/vendor/courier/components/alert.blade.html).
        var view = name.IndexOf("::", StringComparison.Ordinal) is var at and > 0
            ? $"{name[..at]}::components.{name[(at + 2)..]}"
            : "components/" + name.Replace('.', '/');
        var rendered = await html.PartialAsync(view, new Component(attributes, content, slots));
        output.TagName = null;
        output.Attributes.Clear();
        output.Content.SetHtmlContent(rendered);
    }

    static async Task Slot(TagHelperContext context, TagHelperOutput output)
    {
        var name = output.TagName.StartsWith("x-slot:", StringComparison.Ordinal) ? output.TagName["x-slot:".Length..]
            : output.Attributes["name"]?.Value?.ToString() ?? throw new InvalidOperationException("<x-slot> needs a name: <x-slot name=\"title\"> or <x-slot:title>.");
        if (context.Items.TryGetValue(SlotsKey, out var found) && found is Dictionary<string, IHtmlContent> slots)
            slots[name] = await output.GetChildContentAsync();
        output.SuppressOutput();
    }

    static async Task RenderLive(TagHelperOutput output, string name)
    {
        var parameters = new Dictionary<string, object?>(StringComparer.OrdinalIgnoreCase);
        string? key = null;
        string? model = null;
        var lazy = false;
        foreach (var attribute in output.Attributes)
        {
            var value = Value(attribute);
            switch (attribute.Name)
            {
                case "key": key = value; break;
                case "live:model": model = value; break;
                case "lazy": lazy = value is null or "" or "true" or "lazy"; break;
                default: parameters[Pascal(attribute.Name)] = value; break;
            }
        }
        var rendered = await Live.Render(name, parameters, key, lazy, model);
        output.TagName = null;
        output.Attributes.Clear();
        output.Content.SetHtmlContent(rendered);
    }

    // "step-size" → "StepSize" (property names match case-insensitively anyway).
    static string Pascal(string name) => string.Concat(name.Split('-', '_').Select(p => p.Length == 0 ? p : char.ToUpperInvariant(p[0]) + p[1..]));

    static string? Value(TagHelperAttribute attribute) => attribute.ValueStyle == HtmlAttributeValueStyle.Minimized ? null : attribute.Value switch
    {
        null => null,
        string s => s,
        IHtmlContent content => WebUtility.HtmlDecode(Component.Html(content)),
        var v => v.ToString(),
    };

    static void Spread(TagHelperOutput output, ComponentAttributes spread)
    {
        foreach (var (name, value) in spread.All)
        {
            var existing = output.Attributes[name];
            if (name == "class" && existing is not null)
                output.Attributes.SetAttribute(name, $"{Value(existing)} {value}".Trim());
            else if (existing is null)
                output.Attributes.Add(value is null ? new TagHelperAttribute(name) : new TagHelperAttribute(name, value));
        }
    }

    // The Blade compiler writes @click as &#64;click, because Razor drops @@click from an element with a tag helper.
    static void RestoreAttributeNames(TagHelperOutput output)
    {
        for (var i = 0; i < output.Attributes.Count; i++)
            if (output.Attributes[i] is { } attribute && attribute.Name.StartsWith(Build.BladeCompiler.AttributeAt, StringComparison.Ordinal))
                output.Attributes[i] = new TagHelperAttribute("@" + attribute.Name[Build.BladeCompiler.AttributeAt.Length..], attribute.Value, attribute.ValueStyle);
    }

    // An element targeted by a tag helper loses Razor's conditional attributes: keep them (false/null removes the
    // attribute, true writes its name), so <input checked="@isChecked"> behaves as without this tag helper.
    static void KeepConditionalAttributes(TagHelperOutput output)
    {
        for (var i = output.Attributes.Count - 1; i >= 0; i--)
        {
            var attribute = output.Attributes[i];
            if (attribute.Value is false || (attribute.Value is null && attribute.ValueStyle != HtmlAttributeValueStyle.Minimized))
                output.Attributes.RemoveAt(i);
            else if (attribute.Value is true)
                output.Attributes[i] = new TagHelperAttribute(attribute.Name, attribute.Name, attribute.ValueStyle);
        }
    }
}
