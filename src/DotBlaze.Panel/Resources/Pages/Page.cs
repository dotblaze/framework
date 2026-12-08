using DotBlaze.Actions;
using PageAction = DotBlaze.Actions.Action;

namespace DotBlaze.Panel.Resources.Pages;

public sealed record PageRegistration(Type PageType, string Path);

public abstract class Page
{
    public abstract Type ResourceType { get; }
    public abstract string Operation { get; }
    public virtual Type? RelationManagerType => null;
    public virtual IReadOnlyList<PageAction> GetHeaderActions() => [];
    public virtual Task BeforeSave(IDictionary<string, string> data) => Task.CompletedTask;
    public virtual Task AfterSave(object record) => Task.CompletedTask;
    public static PageRegistration Route<TPage>(string path) where TPage : Page => new(typeof(TPage), path);
}

public class ListRecords<TResource> : Page where TResource : Resource
{
    public override Type ResourceType => typeof(TResource);
    public override string Operation => "list";
    public override IReadOnlyList<PageAction> GetHeaderActions() => [CreateAction.Make()];
}
public class CreateRecord<TResource> : Page where TResource : Resource
{
    public override Type ResourceType => typeof(TResource);
    public override string Operation => "create";
}
public class EditRecord<TResource> : Page where TResource : Resource
{
    public override Type ResourceType => typeof(TResource);
    public override string Operation => "edit";
    public override IReadOnlyList<PageAction> GetHeaderActions() => [DeleteAction.Make()];
}
public class ManageRelatedRecords<TResource, TRelationManager> : Page
    where TResource : Resource where TRelationManager : Resource, RelationManagers.IRelationManager
{
    public override Type ResourceType => typeof(TResource);
    public override string Operation => "relation";
    public override Type? RelationManagerType => typeof(TRelationManager);
}

public class ViewRecord<TResource> : Page where TResource : Resource
{
    public override Type ResourceType => typeof(TResource);
    public override string Operation => "view";
}
