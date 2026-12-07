using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.UI;

/// <summary>Registers built-in views and publishes assets or optional local overrides without remote downloads.</summary>
public sealed class UiProvider : Provider
{
    internal const string ComboboxScript = "wwwroot/js/ui-combobox.js";
    internal static readonly string[] Components = ["accordion", "autocomplete", "avatar", "badge", "brand", "breadcrumbs", "button", "calendar", "callout", "card", "carousel", "chart", "checkbox", "color-picker", "combobox", "command", "composer", "context", "date-picker", "datetime-picker", "dropdown", "editor", "field", "file-upload", "flag", "heading", "icon", "input", "item", "kanban", "modal", "navbar", "otp-input", "pagination", "phone", "pillbox", "popover", "profile", "progress", "radio", "select", "separator", "skeleton", "slider", "switch", "table", "tabs", "text", "textarea", "time-picker", "timeline", "toast", "toggle", "tooltip"];

    internal const string InteractiveScript = "wwwroot/js/ui-components.js";
    const string WidgetsScript = "wwwroot/js/ui-widgets.js";
    const string VendorDirectory = "wwwroot/vendor/ui/";
    internal static readonly HashSet<string> Interactive = ["dropdown", "modal", "tooltip", "tabs", "toast", "command", "context", "carousel", "pillbox", "composer", "kanban"];

    internal static readonly Dictionary<string, string[]> Widgets = new()
    {
        ["editor"] = ["purify.js", "marked.js", "turndown.js", "quill.js", "quill.css"],
        ["chart"] = ["chart.js"],
        ["calendar"] = ["flatpickr.js", "flatpickr.css"],
        ["date-picker"] = ["flatpickr.js", "flatpickr.css"],
        ["datetime-picker"] = ["flatpickr.js", "flatpickr.css"],
        ["time-picker"] = ["flatpickr.js", "flatpickr.css"],
        ["kanban"] = ["sortable.js"],
    };

    /// <summary>The vendor libraries the widgets use (chart.js, flatpickr, quill…), by file name.</summary>
    public static IReadOnlySet<string> VendorFiles { get; } = Widgets.Values.SelectMany(files => files).ToHashSet();

    // Vendor files precede the widgets script, which uses their globals.
    internal static readonly string[] AssetPaths = new[] { ComboboxScript, InteractiveScript }
            .Concat(Widgets.Values.SelectMany(files => files).Distinct().Select(file => VendorDirectory + file))
            .Append(WidgetsScript).Select(path => path["wwwroot".Length..]).ToArray();

    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(options =>
            options.ViewLocationExpanders.Add(new UiViewLocationExpander()));
        services.AddMvcCore().AddApplicationPart(typeof(UiProvider).Assembly);
        var assets = new Dictionary<string, string>
        {
            ["DotBlaze.UI.assets.ui.css"] = "resources/css/ui.css",
            ["DotBlaze.UI.assets.ui-combobox.js"] = ComboboxScript,
            ["DotBlaze.UI.assets.ui-components.js"] = InteractiveScript,
            ["DotBlaze.UI.assets.ui-widgets.js"] = WidgetsScript,
        };
        foreach (var asset in Widgets.Values.SelectMany(files => files).Distinct().Append("LICENSES.txt"))
            assets["DotBlaze.UI.vendor." + asset] = VendorDirectory + asset;
        Publishes(services, assets, "ui-assets");
        foreach (var name in Components)
            Publishes(services, new Dictionary<string, string>
            {
                [$"DotBlaze.UI.components.{name}.blade.html"] = $"resources/views/components/ui/{name}.blade.html",
            }, "ui-" + name);
    }
}
