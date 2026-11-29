using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.UI;

/// <summary>Publishes the installed package's catalog without remote downloads.</summary>
public sealed class UiProvider : Provider
{
    internal const string ComboboxScript = "wwwroot/js/ui-combobox.js";
    internal static readonly string[] Components = ["accordion", "autocomplete", "avatar", "badge", "brand", "breadcrumbs", "button", "calendar", "callout", "card", "carousel", "chart", "checkbox", "color-picker", "combobox", "command", "composer", "context", "date-picker", "datetime-picker", "dropdown", "editor", "field", "file-upload", "flag", "heading", "icon", "input", "item", "kanban", "modal", "navbar", "otp-input", "pagination", "phone", "pillbox", "popover", "profile", "progress", "radio", "select", "separator", "skeleton", "slider", "switch", "table", "tabs", "text", "textarea", "time-picker", "timeline", "toast", "toggle", "tooltip"];

    internal const string InteractiveScript = "wwwroot/js/ui-components.js";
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

    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["DotBlaze.UI.assets.ui.css"] = "resources/css/ui.css" }, "ui-assets");
        foreach (var name in Components)
        {
            var files = new Dictionary<string, string> { [$"DotBlaze.UI.components.{name}.blade.html"] = $"resources/views/components/ui/{name}.blade.html" };
            // Publish only the script needed by this component; no bundler is required.
            if (name == "combobox") files["DotBlaze.UI.assets.ui-combobox.js"] = ComboboxScript;
            if (Interactive.Contains(name)) files["DotBlaze.UI.assets.ui-components.js"] = InteractiveScript;
            if (Widgets.TryGetValue(name, out var vendor))
            {
                foreach (var asset in vendor.Append("LICENSES.txt")) files["DotBlaze.UI.vendor." + asset] = "wwwroot/vendor/ui/" + asset;
                files["DotBlaze.UI.assets.ui-widgets.js"] = "wwwroot/js/ui-widgets.js";
            }
            Publishes(services, files, "ui-" + name);
        }
    }
}
