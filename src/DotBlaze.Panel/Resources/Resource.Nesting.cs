using System.Linq.Expressions;
using DotBlaze.Support;
using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze.Panel.Resources;

public abstract partial class Resource<T>
{
    internal sealed override Type ModelType => typeof(T);
    internal sealed override async Task<object> FindParentRecord(string id)
    {
        var record = await Find(id);
        return await CanAccessAsParent(record) ? record : throw new AuthorizationException();
    }
    /// <summary>
    /// Whether nested resources (and relation managers with a RelatedResource) may be opened under this record. Allowed by
    /// default: a nested resource answers for its own records. Return <c>CanViewRecord(record)</c> to also require the parent's policy.
    /// </summary>
    protected virtual Task<bool> CanAccessAsParent(T record) => Task.FromResult(true);
    internal virtual Resource<T>? RelatedDefinition => null;

    INavigationBase ParentRelationship()
    {
        var registration = GetParentResourceRegistration() ?? throw new AuthorizationException();
        var definition = ParentDefinition ?? PanelContext.Current.Panel!.ResourceDefinition(registration.ResourceType);
        var model = Facade.Resolve<DatabaseManager>().Context(Connection).Model;
        var parent = model.FindEntityType(definition.ModelType)!;
        var candidates = parent.GetNavigations().Cast<INavigationBase>().Concat(parent.GetSkipNavigations())
            .Where(n => n.IsCollection && n.TargetEntityType.ClrType == typeof(T));
        var navigation = registration.RelationshipName is { } name
            ? candidates.SingleOrDefault(n => n.Name == name)
            : candidates.SingleOrDefault();
        if (navigation is null) throw new InvalidOperationException("Configure a mapped parent collection with Relationship().");
        var inverse = navigation is INavigation normal ? normal.Inverse?.Name : ((ISkipNavigation)navigation).Inverse?.Name;
        if (registration.InverseRelationshipName is { } expected && inverse != expected)
            throw new InvalidOperationException("The inverse relationship does not match the parent collection.");
        return navigation;
    }
    internal sealed override string ParentRelationshipName => ParentRelationship().Name;
    Query<T> ScopeToParent(Query<T> query)
    {
        if (GetParentResourceRegistration() is null) return query;
        if (ParentDefinition is null || ParentRecord is null) throw new AuthorizationException();
        var navigation = ParentRelationship();
        if (navigation is INavigation { IsOnDependent: false } normal)
        {
            var value = normal.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(ParentRecord);
            return PropertyPath.WhereEquals(query, normal.ForeignKey.Properties.Single().Name, value);
        }
        if (navigation is ISkipNavigation { Inverse: { } inverse } pivot)
        {
            var related = Expression.Parameter(typeof(T), "related");
            var owner = Expression.Parameter(ParentDefinition!.ModelType, "owner");
            var key = pivot.ForeignKey.PrincipalKey.Properties.Single();
            var match = Expression.Equal(Expression.Property(owner, key.Name), Expression.Constant(key.PropertyInfo!.GetValue(ParentRecord), key.ClrType));
            var any = Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [owner.Type], Expression.Property(related, inverse.Name), Expression.Lambda(match, owner));
            return query.Where(Expression.Lambda<Func<T, bool>>(any, related));
        }
        throw new InvalidOperationException("Nested resources require a has-many or inverse many-to-many relationship with single-column keys.");
    }
    void AssignParent(T record)
    {
        if (GetParentResourceRegistration() is not null && ParentRelationship() is INavigation navigation)
            navigation.ForeignKey.Properties.Single().PropertyInfo!.SetValue(record,
                navigation.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(ParentRecord));
    }
    async Task AttachToParent(T record)
    {
        if (GetParentResourceRegistration() is null || ParentRelationship() is not ISkipNavigation pivot) return;
        var context = Facade.Resolve<DatabaseManager>().Context(Connection);
        var collection = context.Entry(ParentRecord!).Collection(pivot.Name);
        await collection.LoadAsync();
        var values = collection.CurrentValue ?? throw new InvalidOperationException("Initialize the parent collection.");
        ((ICollection<T>)values).Add(record);
        await context.SaveChangesAsync();
    }
}
