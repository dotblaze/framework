using System.Globalization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using System.Text;
using System.Text.RegularExpressions;

[assembly: DotBlaze.DotBlazePackage]

namespace DotBlaze.Permission;

[Migration("2026_12_20_000001_create_permission_tables")]
public sealed class CreatePermissions : Migration
{
    public override void Up()
    {
        Schema.Create("permission_scopes", t =>
        {
            t.Id();
            t.String("scope_key", 192).Unique();
            t.BigInteger("revision");
        });
        Schema.Create("permission_roles", t =>
        {
            t.Id();
            t.ForeignId("scope_id").Constrained("permission_scopes");
            t.String("name", 64);
            t.Unique("scope_id", "name");
        });
        Schema.Create("permission_grants", t =>
        {
            t.Id();
            t.ForeignId("role_id").Constrained("permission_roles");
            t.String("code", 96);
            t.Unique("role_id", "code");
        });
        Schema.Create("permission_assignments", t =>
        {
            t.Id();
            t.ForeignId("role_id").Constrained("permission_roles");
            t.String("subject_key", 192);
            t.Unique("role_id", "subject_key");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("permission_assignments");
        Schema.DropIfExists("permission_grants");
        Schema.DropIfExists("permission_roles");
        Schema.DropIfExists("permission_scopes");
    }
}

public sealed class PermissionProvider : Provider
{
    public override void Register(IServiceCollection services, IConfiguration config) => services.AddScoped<RequestGrants>();
}

// Cache only read-only HTTP checks. Never keep decisions on a singleton panel, job or transaction.
internal sealed class RequestGrants
{
    internal readonly Dictionary<(string Scope, string Subject), HashSet<string>> Values = [];
}

public sealed record Role(string Name, string[] Permissions, string[] Members);
public sealed record RoleDirectory(long Revision, Role[] Roles);
public sealed class StaleRolesException() : InvalidOperationException("Roles changed. Reload before saving.");

/// <summary>Use a fresh instance for each request and tenant. Mutators are privileged application operations.</summary>
public sealed class Permissions
{
    readonly Func<string, Task<bool>> member;
    public string Scope { get; }
    public IReadOnlyList<string> Codes { get; }

    public Permissions(string scope, IEnumerable<string> codes, Func<string, Task<bool>> member)
    {
        Scope = ValidKey(scope);
        Codes = codes.Distinct().Order().ToArray();
        if (Codes.Any(c => !Regex.IsMatch(c, @"\A[a-z][a-z0-9._-]{0,95}\z"))) throw new ArgumentException("Invalid permission code.");
        this.member = member ?? throw new ArgumentNullException(nameof(member));
    }

    static string ValidKey(string value) => value is not null && Regex.IsMatch(value, @"\A[a-z0-9:_-]{1,192}\z")
        ? value : throw new ArgumentException("An explicit normalized identity is required.");

    public static string Identity(string alias, object id)
    {
        if (!Regex.IsMatch(alias, @"\A[a-z][a-z0-9_-]*\z")) throw new ArgumentException("Invalid identity alias.");
        return ValidKey(alias + ":" + (id switch
        {
            Guid guid => "g:" + guid.ToString("N"),
            string s when s.Length > 0 => "s:" + Convert.ToHexStringLower(new UTF8Encoding(false, true).GetBytes(s)),
            int or long or short or uint or ulong => "n:" + Convert.ToString(id, CultureInfo.InvariantCulture),
            _ => throw new ArgumentException("Use a string, integer or Guid identifier.")
        }));
    }

    TableQuery Scopes() => DB.Table("permission_scopes").Where("scope_key", Scope);
    static TableQuery Roles(long id) => DB.Table("permission_roles").Where("scope_id", id);
    static TableQuery Grants() => DB.Table("permission_grants");
    static TableQuery Assignments() => DB.Table("permission_assignments");
    sealed class ScopeRow { public long Id { get; set; } public long Revision { get; set; } }
    sealed class RoleRow { public long Id { get; set; } public string Name { get; set; } = ""; }
    sealed class Grant { public long RoleId { get; set; } public string Code { get; set; } = ""; }
    sealed class Assignment { public long RoleId { get; set; } public string SubjectKey { get; set; } = ""; }

    static RequestGrants? Cache => ServiceScope.TryCurrent?.GetService<Microsoft.AspNetCore.Http.IHttpContextAccessor>()
        ?.HttpContext?.Request.Method == "GET" ? ServiceScope.Current.GetService<RequestGrants>() : null;

    public async Task<bool> HasPermission(string subject, string code)
    {
        if (!Codes.Contains(code) || !await member(ValidKey(subject))) return false;
        var cache = DB.Connection().Context.Database.CurrentTransaction is null ? Cache : null;
        if (cache is not null && cache.Values.TryGetValue((Scope, subject), out var prior)) return prior.Contains(code);
        var granted = await Assignments()
            .Join("permission_roles", "permission_roles.id", "=", "permission_assignments.role_id")
            .Join("permission_scopes", "permission_scopes.id", "=", "permission_roles.scope_id")
            .Join("permission_grants", "permission_grants.role_id", "=", "permission_roles.id")
            .Where("scope_key", Scope).Where("subject_key", subject).Pluck("code");
        var permissions = granted.OfType<string>().ToHashSet(StringComparer.Ordinal);
        if (cache is not null) cache.Values[(Scope, subject)] = permissions;
        return permissions.Contains(code);
    }

    public async Task<RoleDirectory> Read()
    {
        var scope = await Scopes().First<ScopeRow>();
        if (scope is null) return new(0, []);
        var roles = await Roles(scope.Id).OrderBy("name").Get<RoleRow>();
        var ids = roles.Select(r => r.Id).ToArray();
        var grants = (await Grants().WhereIn("role_id", ids).Get<Grant>()).ToLookup(g => g.RoleId, g => g.Code);
        var users = (await Assignments().WhereIn("role_id", ids).Get<Assignment>()).ToLookup(a => a.RoleId, a => a.SubjectKey);
        if (Convert.ToInt64(await Scopes().Value("revision")) != scope.Revision) throw new StaleRolesException();
        return new(scope.Revision, roles.Select(r => new Role(r.Name, grants[r.Id].Order().ToArray(), users[r.Id].Order().ToArray())).ToArray());
    }

    Task Change(long revision, Func<long, Task> apply) => DB.Transaction(async () =>
    {
        Cache?.Values.Clear();
        if (revision == 0 && !await Scopes().Exists())
            await DB.Table("permission_scopes").Insert(new { scope_key = Scope, revision = 0L });
        if (await Scopes().Where("revision", revision).Update(new { revision = checked(revision + 1) }) != 1)
            throw new StaleRolesException();
        await apply(Convert.ToInt64(await Scopes().Value("id")));
    });

    public Task SetRole(string name, IEnumerable<string> permissions, long revision) => Change(revision, async scope =>
    {
        if (!Regex.IsMatch(name, @"\A[a-z][a-z0-9_-]{0,63}\z")) throw new ArgumentException("Invalid role name.");
        var codes = permissions.Distinct().ToArray();
        if (codes.Except(Codes).Any()) throw new ArgumentException("Unknown permission.");
        var role = await Roles(scope).Where("name", name).First<RoleRow>();
        var id = role?.Id ?? await DB.Table("permission_roles").InsertGetId(new { scope_id = scope, name });
        await Grants().Where("role_id", id).Delete();
        foreach (var code in codes) await Grants().Insert(new { role_id = id, code });
    });

    public Task DeleteRole(string name, long revision) => Change(revision, async scope =>
    {
        var role = await Roles(scope).Where("name", name).First<RoleRow>();
        if (role is null || role.Name != name || await Assignments().Where("role_id", role.Id).Exists())
            throw new ArgumentException("Choose an existing role with no assignments.");
        await Grants().Where("role_id", role.Id).Delete();
        await Roles(scope).Where("id", role.Id).Delete();
    });

    public Task AssignRole(string subject, string name, long revision) => ChangeRoles(subject, [name], revision, true);
    public Task RevokeRole(string subject, string name, long revision) => ChangeRoles(subject, [name], revision, false);
    public Task SyncRoles(string subject, IEnumerable<string> names, long revision) => ChangeRoles(subject, names, revision, null);

    Task ChangeRoles(string subject, IEnumerable<string> names, long revision, bool? add) => Change(revision, async scope =>
    {
        if (!await member(ValidKey(subject))) throw new AuthorizationException();
        var roles = (await Roles(scope).Get<RoleRow>()).ToDictionary(r => r.Name, r => r.Id);
        var selected = names.Distinct().Select(n => roles.TryGetValue(n, out var id) ? id : throw new ArgumentException("Unknown role.")).ToArray();
        TableQuery Current() => Assignments().Where("subject_key", subject);
        if (add is null) await Current().WhereIn("role_id", roles.Values).Delete();
        foreach (var id in selected)
        {
            if (add == false) await Current().Where("role_id", id).Delete();
            else if (!await Current().Where("role_id", id).Exists())
                await Assignments().Insert(new { role_id = id, subject_key = subject });
        }
    });
}
