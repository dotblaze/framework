using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.UI;

/// <summary>Publishes the installed package's catalog without remote downloads.</summary>
public sealed class UiProvider : Provider
{
    internal const string ComboboxScript = "wwwroot/js/ui-combobox.js";
    internal static readonly string[] Components = ["avatar", "button", "checkbox", "combobox", "field", "input", "select", "textarea"];

    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["DotBlaze.UI.assets.ui.css"] = "resources/css/ui.css" }, "ui-assets");
        foreach (var name in Components)
        {
            var files = new Dictionary<string, string> { [$"DotBlaze.UI.components.{name}.blade.html"] = $"resources/views/components/ui/{name}.blade.html" };
            // The combobox is the only component with a script; it is served as a static file, no bundler needed.
            if (name == "combobox") files["DotBlaze.UI.assets.ui-combobox.js"] = ComboboxScript;
            Publishes(services, files, "ui-" + name);
        }
    }
}
