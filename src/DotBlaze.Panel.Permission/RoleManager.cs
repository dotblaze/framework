using DotBlaze.Panel.Contracts;
using DotBlaze.Permission;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Panel.Permission;

internal sealed class LastAdministratorException() : InvalidOperationException("The last role administrator cannot be removed.");

public sealed class RolesProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) =>
        services.AddMvcCore().AddApplicationPart(typeof(RolesProvider).Assembly);
}

public sealed record RoleAccess(Permissions Store, string Operator, IReadOnlyDictionary<string, string> Members);
public sealed record RoleChange(string Scope, string Operator, string Kind, string Target, string[] Before, string[] After);

public sealed class RoleManager(Func<PanelContext, Task<RoleAccess>> resolve, Func<RoleChange, Task> audit) : IPlugin
{
    public const string View = "roles.view", Manage = "roles.manage", Grant = "roles.grant", Assign = "roles.assign";
    public static IReadOnlyList<string> Abilities => [View, Manage, Grant, Assign];
    public string GetId() => "roles";
    public void Register(Panel panel) => panel.Pages(typeof(RolesPage));

    internal static RoleManager Current => PanelContext.Current.Panel?.GetPlugin("roles") as RoleManager ?? throw new AuthorizationException();

    internal async Task<RoleAccess> Resolve()
    {
        var context = PanelContext.Current;
        if (context.Panel is null || context.Panel.HasTenancy && context.Tenant is null) throw new AuthorizationException();
        return await resolve(context);
    }

    internal static string[] Rights(RoleDirectory directory, string subject) =>
        directory.Roles.Where(r => r.Members.Contains(subject)).SelectMany(r => r.Permissions).Distinct().ToArray();

    internal async Task<RoleChange> Validate(RoleAccess access, RoleDirectory directory, string kind, string target, string[] choices)
    {
        var rights = Rights(directory, access.Operator);
        if (!await access.Store.HasPermission(access.Operator, View) || !access.Members.ContainsKey(access.Operator))
            throw new AuthorizationException();
        string[] before;
        if (kind is "role" or "delete-role")
        {
            if (kind == "delete-role" && (choices.Length > 0 || !directory.Roles.Any(r => r.Name == target && r.Members.Length == 0)))
                throw new AuthorizationException();
            if (!rights.Contains(Manage) || !rights.Contains(Grant) || choices.Except(access.Store.Codes).Any())
                throw new AuthorizationException();
            before = directory.Roles.SingleOrDefault(r => r.Name == target)?.Permissions ?? [];
            if (choices.Concat(before).Except(rights).Any()) throw new AuthorizationException();
        }
        else
        {
            if (kind != "member" || !rights.Contains(Assign) || !access.Members.ContainsKey(target)
                || choices.Except(directory.Roles.Select(r => r.Name)).Any()) throw new AuthorizationException();
            before = directory.Roles.Where(r => r.Members.Contains(target)).Select(r => r.Name).ToArray();
            if (directory.Roles.Where(r => choices.Contains(r.Name) || before.Contains(r.Name))
                .SelectMany(r => r.Permissions).Except(rights).Any()) throw new AuthorizationException();
        }
        return new(access.Store.Scope, access.Operator, kind, target, before, choices);
    }

    internal Task Save(long revision, string kind, string target, string[] choices) => DB.Transaction(async () =>
    {
        var access = await Resolve();
        var directory = await access.Store.Read();
        if (directory.Revision != revision) throw new StaleRolesException();
        var change = await Validate(access, directory, kind, target, choices);
        if (kind == "role") await access.Store.SetRole(target, choices, revision);
        else if (kind == "delete-role") await access.Store.DeleteRole(target, revision);
        else await access.Store.SyncRoles(target, choices, revision);
        var updated = await access.Store.Read();
        if (!access.Members.Keys.Any(k => !Abilities.Except(Rights(updated, k)).Any()))
            throw new LastAdministratorException();
        await audit(change);
    });
}

public sealed class RolesPage : Pages.Page
{
    public override string Title => "Roles and permissions";
    public override string Slug => "roles";
    public override string? View => "/Views/Roles/Page.blade.html";
    public override async Task<bool> CanAccess()
    {
        var access = await RoleManager.Current.Resolve();
        return access.Members.ContainsKey(access.Operator) && await access.Store.HasPermission(access.Operator, RoleManager.View);
    }
}

[LiveName("panel::role-manager")]
public sealed class RolesComponent(PanelRuntime runtime) : LiveComponent
{
    [Locked] public string PanelId { get; set; } = "";
    [Locked] public string? TenantKey { get; set; }
    [Locked] public long Revision { get; set; }
    [Locked] public string Kind { get; set; } = "";
    [Locked] public string Target { get; set; } = "";
    [Locked] public string[] Selection { get; set; } = [];
    [Locked] public bool Reviewing { get; set; }
    public string NewRole { get; set; } = "";
    public RoleDirectory Directory { get; private set; } = null!;
    public RoleAccess Access { get; private set; } = null!;
    public RoleChange? Preview { get; private set; }
    public string Message { get; private set; } = "";
    public override string View => "/Views/Roles/Manager.blade.html";

    public override Task Mount() => Load();
    public override Task Hydrate() => Load();

    async Task Load()
    {
        await runtime.Initialize(PanelId, TenantKey);
        Access = await RoleManager.Current.Resolve();
        if (!Access.Members.ContainsKey(Access.Operator) || !await Access.Store.HasPermission(Access.Operator, RoleManager.View))
            throw new AuthorizationException();
        Directory = await Access.Store.Read();
    }

    public override async Task Rendering()
    {
        if (Kind != "" && Directory.Revision != Revision)
        {
            Cancel();
            Message = "Roles changed. Select a role or member again.";
        }
        if (Reviewing) Preview = await RoleManager.Current.Validate(Access, Directory, Kind, Target, Selection);
    }

    public void Edit(string kind, string target)
    {
        Reviewing = false;
        Revision = Directory.Revision;
        Kind = kind;
        Target = target;
        if (kind == "role") Selection = Directory.Roles.SingleOrDefault(r => r.Name == target)?.Permissions ?? throw new AuthorizationException();
        else if (kind == "member" && Access.Members.ContainsKey(target))
            Selection = Directory.Roles.Where(r => r.Members.Contains(target)).Select(r => r.Name).ToArray();
        else throw new AuthorizationException();
    }

    public void Create()
    {
        if (NewRole is null || !System.Text.RegularExpressions.Regex.IsMatch(NewRole, @"\A[a-z][a-z0-9_-]{0,63}\z")
            || Directory.Roles.Any(r => r.Name == NewRole))
        {
            Message = "Enter a unique lowercase role name using letters, digits, _ or -.";
            return;
        }
        Revision = Directory.Revision;
        Kind = "role";
        Target = NewRole;
        Reviewing = false;
        Selection = [];
    }

    public void ReviewDeletion()
    {
        if (Kind != "role" || !Directory.Roles.Any(r => r.Name == Target && r.Members.Length == 0))
            throw new AuthorizationException();
        Kind = "delete-role";
        Selection = [];
        Reviewing = true;
    }

    public void Toggle(string value)
    {
        if (!Choices.Contains(value)) throw new AuthorizationException();
        Reviewing = false;
        Selection = Selection.Contains(value) ? Selection.Except([value]).ToArray() : [.. Selection, value];
    }
    public IEnumerable<string> Choices => Kind == "role" ? Access.Store.Codes : Directory.Roles.Select(r => r.Name);
    public void Review() => Reviewing = Kind != "";
    public void Cancel() { Reviewing = false; Kind = Target = NewRole = ""; Selection = []; }

    public async Task Confirm()
    {
        if (!Reviewing) throw new AuthorizationException();
        try
        {
            await RoleManager.Current.Save(Revision, Kind, Target, Selection);
            Message = "Changes saved.";
        }
        catch (StaleRolesException) { Message = "Roles changed. Review the latest permissions."; }
        catch (LastAdministratorException e) { Message = e.Message; }
        Cancel();
        await Load();
    }
}
