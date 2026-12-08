using DotBlaze.Panel.Resources.RelationManagers;

namespace DotBlaze.Panel.Live;

[LiveName("panel::relation-manager")]
public sealed partial class RelationManagerComponent(PanelRuntime runtime) : PanelFormComponent
{
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string PageKey { get; set; } = "";
    [Locked] public string OwnerId { get; set; } = "";
    [Locked] public string Relation { get; set; } = "";
    [Locked] public string? TenantKey { get; set; }
    [Locked] public string? EditingId { get; set; }
    [Locked] public string? Operation { get; set; }
    public string Search { get; set; } = "";
    public string Sort { get; set; } = "";
    public bool Descending { get; set; }
    public int PageNumber { get; set; } = 1;
    public string AttachedId { get; set; } = "";
    public string AttachSearch { get; set; } = "";
    public Resource Manager { get; private set; } = null!;
    public ResourcePage Records { get; private set; } = null!;
    public ResourceForm? Form { get; private set; }
    public IReadOnlyDictionary<string, string> Options { get; private set; } = new Dictionary<string, string>();
    public bool CanCreate { get; private set; }
    public bool CanAttach { get; private set; }
    public override string View => "/Views/Panel/RelationManager.blade.html";
    async Task<Resource> Resolve(bool write = false)
    {
        await runtime.Initialize(PanelId, TenantKey);
        return await runtime.Relation(PanelId, PageKey, OwnerId, Relation, write);
    }
    public override async Task Hydrate() => Manager = await Resolve();
    public override async Task Mount() => Manager = await Resolve();
    protected override Task<Resource> FormResource() => Resolve(true);
    public override async Task Rendering()
    {
        Manager ??= await Resolve();
        if (Search is null || Search.Length > 200 || PageNumber is < 1 or > 1000000 || Sort is null || Sort.Length > 0 && !Manager.Columns.Any(c => c.Name == Sort && c.IsSortable)) throw new LiveException("Invalid table parameters.");
        Records = await Manager.List(Search, Sort, Descending, PageNumber, new Dictionary<string, string>());
        CanCreate = await Manager.CanCreate();
        CanAttach = ((IRelationManager)Manager).CanAttachRecords;
        if (Operation is "create" or "edit") Form = new(EditingId, Values(), Errors.ToDictionary(e => e.Key.StartsWith("data.", StringComparison.OrdinalIgnoreCase) ? e.Key[5..] : e.Key, e => e.Value[0], StringComparer.OrdinalIgnoreCase));
        if (Operation == "attach") Options = await ((IRelationManager)Manager).AttachOptions(AttachSearch);
    }
    public async Task CreateRecord()
    {
        Manager = await Resolve(true);
        if (!await Manager.CanCreate()) throw new AuthorizationException();
        EditingId = null; Operation = "create"; Fill(await Manager.NewForm(), Manager); ResetErrors();
    }
    public async Task EditRecord(string id)
    {
        Manager = await Resolve(true);
        Fill(await Manager.Edit(id), Manager); EditingId = id; Operation = "edit"; ResetErrors();
    }
    public async Task DeleteRecord(string id)
    {
        Manager = await Resolve(true); await Manager.ConfirmDelete(id); EditingId = id; Operation = "delete"; ResetErrors();
    }
    public async Task AttachRecord()
    {
        Manager = await Resolve(true);
        Options = await ((IRelationManager)Manager).AttachOptions(""); Operation = "attach"; AttachedId = ""; ResetErrors();
    }
    public async Task DetachRecord(string id)
    {
        Manager = await Resolve(true); EditingId = id; Operation = "detach"; ResetErrors();
    }
    public async Task ConfirmAction()
    {
        Manager = await Resolve(true); ResetErrors();
        if (Operation is "create" or "edit")
        {
            var form = await Manager.Save(Operation == "create" ? null : EditingId, FormInput(), uploads: Uploads, multipleUploads: MultipleUploads);
            if (form.Errors.Count > 0) { foreach (var (key, error) in form.Errors) AddError("Data." + key, error); return; }
        }
        else if (Operation == "delete") await Manager.Delete(EditingId!);
        else if (Operation == "attach") await ((IRelationManager)Manager).Attach(AttachedId);
        else if (Operation == "detach") await ((IRelationManager)Manager).Detach(EditingId!);
        else throw new AuthorizationException();
        CancelAction();
    }
    public void CancelAction() { Operation = null; EditingId = null; Form = null; Data.Clear(); Uploads.Clear(); MultipleUploads.Clear(); RepeaterData.Clear(); ResetErrors(); }
    public void ApplySearch() => PageNumber = 1;
    public void SortBy(string column) { Descending = Sort == column && !Descending; Sort = column; PageNumber = 1; }
    public void GoToPage(int page) => PageNumber = page;
}
