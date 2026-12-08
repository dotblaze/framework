using Microsoft.AspNetCore.Mvc.Razor;

namespace DotBlaze.UI;

internal sealed class UiViewLocationExpander : IViewLocationExpander
{
    public void PopulateValues(ViewLocationExpanderContext context) { }

    public IEnumerable<string> ExpandViewLocations(ViewLocationExpanderContext context, IEnumerable<string> viewLocations)
    {
        foreach (var location in viewLocations) yield return location;
        const string prefix = "components/ui/";
        if (context.ViewName.StartsWith(prefix, StringComparison.Ordinal)
            && UiProvider.Components.Contains(context.ViewName[prefix.Length..], StringComparer.Ordinal))
            yield return "/components/" + context.ViewName[prefix.Length..] + ".blade.html";
    }
}
