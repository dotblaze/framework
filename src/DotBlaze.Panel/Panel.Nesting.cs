using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

public partial class PanelOptions
{
    internal Resource ResourceDefinition(Type type) => ResourceTypes.Contains(type)
        ? (Resource)Facade.Resolve<IServiceProvider>().GetRequiredService(type)
        : throw new InvalidOperationException($"Register parent/related resource {type.Name} with this panel.");

    internal IReadOnlyList<Resource> Ancestors(Resource resource)
    {
        var result = new List<Resource>();
        var seen = new HashSet<Type> { resource.GetType() };
        while (resource.GetParentResourceRegistration() is { } parent)
        {
            if (!seen.Add(parent.ResourceType)) throw new InvalidOperationException("Nested resources cannot have cyclic parents.");
            resource = ResourceDefinition(parent.ResourceType);
            result.Insert(0, resource);
        }
        return result;
    }
    internal static string ParentParameter(Resource resource) => "parent_" + resource.Slug.Replace('-', '_');
    internal string ResourcePath(Resource resource) => string.Concat(Ancestors(resource).Select(r => "/" + r.Slug + "/{" + ParentParameter(r) + "}")) + "/" + resource.Slug;

    internal string ExpandParents(string path, IReadOnlyDictionary<string, string>? parents = null)
    {
        if (!path.Contains("{parent_", StringComparison.Ordinal)) return path;
        parents ??= PanelContext.Current.ParentRecords;
        return System.Text.RegularExpressions.Regex.Replace(path, "\\{(parent_[^}]+)\\}", m =>
            parents.TryGetValue(m.Groups[1].Value, out var id) ? Uri.EscapeDataString(id) : throw new InvalidOperationException("A nested URL requires every parent record."));
    }

    internal string NestedIndexUrl(Resource resource, IReadOnlyDictionary<string, string>? parents = null)
    {
        parents ??= PanelContext.Current.ParentRecords;
        var registration = resource.GetParentResourceRegistration()!;
        var parent = ResourceDefinition(registration.ResourceType);
        if (!parents.TryGetValue(ParentParameter(parent), out var id)) throw new InvalidOperationException("A nested URL requires its parent record.");
        var relationship = resource.ParentRelationshipName;
        var key = registration.PageKey ?? System.Text.RegularExpressions.Regex.Replace(relationship, "(?<=[a-z0-9])([A-Z])", "-$1").ToLowerInvariant();
        if (Routes.TryGetValue(parent.Slug + "." + key, out var page) && page.Operation == "relation")
            return ContentRoot + ExpandParents(page.Path, parents).Replace("{record}", Uri.EscapeDataString(id));
        var operation = Routes.Values.Any(r => r.ResourceType == parent.GetType() && r.Operation == "view") ? "view"
            : Routes.Values.Any(r => r.ResourceType == parent.GetType() && r.Operation == "edit") ? "edit" : "list";
        var url = ResourceUrl(parent, operation, id, parents);
        return operation is "view" or "edit" ? url + "?relation=" + Uri.EscapeDataString(relationship) : url;
    }
}
