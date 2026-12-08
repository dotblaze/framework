using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Panel;

public sealed partial class PanelRuntime
{
    internal void SetParents(IReadOnlyDictionary<string, string> parents) => PanelContext.Current.ParentRecords = new Dictionary<string, string>(parents);
    internal Dictionary<string, string> RequestParents() => accessor.HttpContext?.Request.RouteValues
        .Where(v => v.Key.StartsWith("parent_", StringComparison.Ordinal) && v.Value is not null)
        .ToDictionary(v => v.Key, v => v.Value!.ToString()!) ?? [];

    async Task ScopeParents(PanelOptions options, Resource resource)
    {
        Resource? previous = null;
        object? owner = null;
        foreach (var ancestor in options.Ancestors(resource))
        {
            ancestor.ParentDefinition = previous;
            ancestor.ParentRecord = owner;
            if (!await ancestor.CanView()) throw new AuthorizationException();
            if (!PanelContext.Current.ParentRecords.TryGetValue(PanelOptions.ParentParameter(ancestor), out var id)) throw new AuthorizationException();
            owner = await ancestor.FindParentRecord(id);
            previous = ancestor;
        }
        resource.ParentDefinition = previous;
        resource.ParentRecord = owner;
    }

    internal async Task<Resource> RelatedResource(PanelOptions options, Resource parent, object owner, Resource manager)
    {
        var relatedType = ((Resources.RelationManagers.IRelationManager)manager).RelatedResource;
        if (relatedType is null) return manager;
        var related = options.ResourceDefinition(relatedType);
        if (related.GetParentResourceRegistration()?.ResourceType != parent.GetType() || related.ModelType != manager.ModelType)
            throw new InvalidOperationException("A related resource must register this parent and the manager's model.");
        related.ParentDefinition = parent;
        related.ParentRecord = owner;
        if (related.ParentRelationshipName != ((Resources.RelationManagers.IRelationManager)manager).Relationship)
            throw new InvalidOperationException("The related resource must use the manager's parent relationship.");
        if (!await related.CanView()) throw new AuthorizationException();
        return related;
    }
}
