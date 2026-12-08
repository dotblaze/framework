namespace DotBlaze.Panel.Resources;

/// <summary>Registers the parent resource and the relationship used to scope a nested resource.</summary>
public sealed class ParentResourceRegistration(Type resourceType)
{
    public Type ResourceType { get; } = resourceType;
    public string? RelationshipName { get; private set; }
    public string? InverseRelationshipName { get; private set; }
    public string? PageKey { get; private set; }
    public static ParentResourceRegistration Make<TResource>() where TResource : global::DotBlaze.Panel.Resource => new(typeof(TResource));
    public ParentResourceRegistration Relationship(string name) { RelationshipName = name; return this; }
    public ParentResourceRegistration InverseRelationship(string name) { InverseRelationshipName = name; return this; }
    public ParentResourceRegistration Page(string key) { PageKey = key; return this; }
}
