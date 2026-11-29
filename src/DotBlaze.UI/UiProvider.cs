using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.UI;

/// <summary>Publishes the installed package's catalog without remote downloads.</summary>
public sealed class UiProvider : Provider
{
    internal static readonly string[] Components = ["avatar", "button", "checkbox", "field", "input", "select", "textarea"];

    public override void Register(IServiceCollection services, IConfiguration config)
    {
        Publishes(services, new Dictionary<string, string> { ["DotBlaze.UI.assets.ui.css"] = "resources/css/ui.css" }, "ui-assets");
        foreach (var name in Components)
            Publishes(services, new Dictionary<string, string> { [$"DotBlaze.UI.components.{name}.blade.html"] = $"resources/views/components/ui/{name}.blade.html" }, "ui-" + name);
    }
}
