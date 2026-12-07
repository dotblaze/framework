using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.UI;

/// <summary>Registers built-in views and publishes assets or optional local overrides without remote downloads.</summary>
public sealed class UiProvider : Provider
{
    internal static readonly string[] Components = ["accordion", "autocomplete", "avatar", "badge", "brand", "breadcrumbs", "button", "calendar", "callout", "card", "carousel", "chart", "checkbox", "color-picker", "combobox", "command", "composer", "context", "date-picker", "datetime-picker", "dropdown", "editor", "field", "file-upload", "flag", "heading", "icon", "input", "item", "kanban", "modal", "navbar", "otp-input", "pagination", "phone", "pillbox", "popover", "profile", "progress", "radio", "select", "separator", "skeleton", "slider", "switch", "table", "tabs", "text", "textarea", "time-picker", "timeline", "toast", "toggle", "tooltip"];

    // Kept for applications that inspect the legacy list of separately published libraries.
    public static IReadOnlySet<string> VendorFiles { get; } = new HashSet<string>();

    public override void Register(IServiceCollection services, IConfiguration config)
    {
        services.Configure<Microsoft.AspNetCore.Mvc.Razor.RazorViewEngineOptions>(options =>
            options.ViewLocationExpanders.Add(new UiViewLocationExpander()));
        services.AddMvcCore().AddApplicationPart(typeof(UiProvider).Assembly);
        var assets = new Dictionary<string, string>
        {
            ["DotBlaze.UI.assets.ui.css"] = "resources/css/ui.css",
            ["DotBlaze.UI.assets.ui.bundle.js"] = "wwwroot/js/ui.bundle.js",
            ["DotBlaze.UI.assets.ui.esm.js"] = "wwwroot/js/ui.esm.js",
            ["DotBlaze.UI.assets.ui.widgets.css"] = "wwwroot/css/ui.widgets.css",
        };
        Publishes(services, assets, "ui-assets");
        foreach (var name in Components)
            Publishes(services, new Dictionary<string, string>
            {
                [$"DotBlaze.UI.components.{name}.blade.html"] = $"resources/views/components/ui/{name}.blade.html",
            }, "ui-" + name);
    }
}
