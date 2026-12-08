using System.Linq.Expressions;
using DotBlaze.Support;
using Microsoft.EntityFrameworkCore.Metadata;

namespace DotBlaze.Panel.Resources.RelationManagers;

public interface IRelationManager
{
    void SetOwner(object owner);
    Type? RelatedResource { get; }
    string Relationship { get; }
    void SetRelatedResource(global::DotBlaze.Panel.Resource? resource);
    Task<IReadOnlyDictionary<string, string>> AttachOptions(string search);
    Task Attach(string id);
    Task Detach(string id);
    bool CanAttachRecords { get; }
}

/// <summary>Forms and tables use the same builders as resources. Parent authorization is checked on every Live request.</summary>
public abstract class RelationManager<TOwner, TRelated> : Resource<TRelated>, IRelationManager
    where TOwner : Model<TOwner>, new() where TRelated : Model<TRelated>, new()
{
    public abstract string Relationship { get; }
    public virtual Type? RelatedResource => null;
    Resource<TRelated>? related;
    internal override Resource<TRelated>? RelatedDefinition => related;
    public void SetRelatedResource(global::DotBlaze.Panel.Resource? resource) => related = resource is null ? null
        : resource as Resource<TRelated> ?? throw new InvalidOperationException("Related resource model does not match.");
    public override string Label => related?.Label ?? base.Label;
    public override string ModelLabel => related?.ModelLabel ?? base.ModelLabel;
    public override DotBlaze.Schemas.Schema Form(DotBlaze.Schemas.Schema schema) => related?.Form(schema) ?? base.Form(schema);
    public override DotBlaze.Schemas.Schema Infolist(DotBlaze.Schemas.Schema schema) => related?.Infolist(schema) ?? base.Infolist(schema);
    public override DotBlaze.Tables.Table<TRelated> Table(DotBlaze.Tables.Table<TRelated> table) => related?.Table(table) ?? base.Table(table);
    public override Task<bool> CanView() => related?.CanView() ?? base.CanView();
    public override Task<bool> CanCreate() => related?.CanCreate() ?? base.CanCreate();
    public TOwner OwnerRecord { get; private set; } = null!;
    public override bool IsScopedToTenant => false; // Ownership is inherited from the authorized, tenant-scoped parent.
    public virtual bool CanAttachRecords => false;
    public virtual string RecordTitleAttribute => KeyName;
    protected virtual Query<TRelated> GetAttachableQuery() => Model<TRelated>.Where(_ => false);
    protected virtual Task<bool> CanAttach(TRelated record) => Gate.Allows("update", record);
    protected virtual Task<bool> CanDetach(TRelated record) => Gate.Allows("update", record);
    public void SetOwner(object owner) => OwnerRecord = owner as TOwner ?? throw new InvalidOperationException("Relation owner type does not match.");
    IEntityType OwnerMetadata => Facade.Resolve<DatabaseManager>().Context(Connection).Model.FindEntityType(typeof(TOwner))!;
    INavigation? Navigation => OwnerMetadata.FindNavigation(Relationship);
    ISkipNavigation? Pivot => OwnerMetadata.FindSkipNavigation(Relationship);
    Expression<Func<TOwner, IEnumerable<TRelated>>> PivotExpression()
    {
        var owner = Expression.Parameter(typeof(TOwner), "owner");
        return Expression.Lambda<Func<TOwner, IEnumerable<TRelated>>>(Expression.Property(owner, Relationship), owner);
    }
    protected sealed override Query<TRelated> ConstrainQuery(Query<TRelated> query)
    {
        if (OwnerRecord is null) throw new AuthorizationException();
        if (Navigation is { IsCollection: true, IsOnDependent: false } navigation && navigation.TargetEntityType.ClrType == typeof(TRelated))
        {
            var key = navigation.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(OwnerRecord);
            return PropertyPath.WhereEquals(query, navigation.ForeignKey.Properties.Single().Name, key);
        }
        if (Pivot is { Inverse: { } inverse } pivot && pivot.TargetEntityType.ClrType == typeof(TRelated))
        {
            var related = Expression.Parameter(typeof(TRelated), "related");
            var owner = Expression.Parameter(typeof(TOwner), "owner");
            var key = pivot.ForeignKey.PrincipalKey.Properties.Single();
            var match = Expression.Equal(Expression.Property(owner, key.Name), Expression.Constant(key.PropertyInfo!.GetValue(OwnerRecord), key.ClrType));
            var any = Expression.Call(typeof(Enumerable), nameof(Enumerable.Any), [typeof(TOwner)], Expression.Property(related, inverse.Name), Expression.Lambda<Func<TOwner, bool>>(match, owner));
            return query.Where(Expression.Lambda<Func<TRelated, bool>>(any, related));
        }
        throw new InvalidOperationException("Relation managers require a mapped has-many or many-to-many collection with single-column keys.");
    }
    protected sealed override Task PrepareRecord(TRelated record, bool creating)
    {
        if (Navigation is { } navigation)
            navigation.ForeignKey.Properties.Single().PropertyInfo!.SetValue(record, navigation.ForeignKey.PrincipalKey.Properties.Single().PropertyInfo!.GetValue(OwnerRecord));
        return Task.CompletedTask;
    }
    protected sealed override async Task AfterRecordSaved(TRelated record, bool creating)
    {
        if (creating && Pivot is not null) await OwnerRecord.ManyToMany(PivotExpression()).Attach(record.GetKey()!);
    }
    public async Task<IReadOnlyDictionary<string, string>> AttachOptions(string search)
    {
        if (!CanAttachRecords || Pivot is null) throw new AuthorizationException();
        var query = GetAttachableQuery();
        if (!string.IsNullOrWhiteSpace(search))
        {
            if (search.Length > 200) throw new ArgumentException("Search is too long.");
            var parameter = Expression.Parameter(typeof(TRelated), "record");
            var title = Expression.Property(parameter, RecordTitleAttribute);
            if (title.Type == typeof(string)) query = query.Where(Expression.Lambda<Func<TRelated, bool>>(Expression.Call(title, nameof(string.Contains), Type.EmptyTypes, Expression.Constant(search)), parameter));
        }
        var options = new Dictionary<string, string>();
        foreach (var record in await query.Take(50).Get())
            if (await CanAttach(record)) options[Id(record)] = PropertyPath.Format(PropertyPath.Read(record, RecordTitleAttribute));
        return options;
    }
    public async Task Attach(string id)
    {
        if (!CanAttachRecords || Pivot is null) throw new AuthorizationException();
        var record = await PropertyPath.WhereEquals(GetAttachableQuery(), KeyName, PropertyPath.Convert(id, PropertyPath.Resolve(typeof(TRelated), KeyName)[0].PropertyType)).FirstOrFail();
        if (!await CanAttach(record)) throw new AuthorizationException();
        await OwnerRecord.ManyToMany(PivotExpression()).Attach(record.GetKey()!);
    }
    public async Task Detach(string id)
    {
        if (!CanAttachRecords || Pivot is null) throw new AuthorizationException();
        var record = await Find(id);
        if (!await CanDetach(record)) throw new AuthorizationException();
        await OwnerRecord.ManyToMany(PivotExpression()).Detach(record.GetKey());
    }
}
