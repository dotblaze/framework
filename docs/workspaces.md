# Workspaces, settings and health checks

- [Try shared teams](#teams)
- [Private table views](#views)
- [Typed settings](#settings)
- [Tenant context](#tenancy)
- [Health checks](#health)

Use matching builds from this checkout or a local NuGet feed. DotBlaze.Settings, DotBlaze.Tenancy and DotBlaze.Health can each be used independently of Panel. DotBlaze.Panel.Teams uses Tenancy and Permission. DotBlaze.Panel.SavedFilters uses Settings. Run migrations after adding a package that supplies tables.

<a name="teams"></a>

## Try shared teams

From [SampleApp](../samples/SampleApp), configure a fresh SQLite database, run `dotnet run -- migrate`, then start the app with `dotnet run`. Register and verify two accounts. Use separate browser profiles.

1. Open `/admin/teams` as the first user, create a team and invite the second account by email.
2. Sign in as the recipient and accept the invitation on `/admin/teams`. The sample sends a database notification after commit. Each invitation is bound to one account, expires after seven days and can be used once. Reinviting replaces the previous code.
3. Open `/teams`, choose the team and create a note. Copy its slug and open `/work/{tenant}/notes/{note:slug}` with the actual numeric team ID and slug. The response includes the title and the generated URL.
4. Keep a notes tab open. Remove the member from the owner's account and try saving from the old member tab. The request should be denied. To leave as owner, first transfer ownership to another member.

The [team provider](../samples/SampleApp/app/Workspaces/TeamPanel.cs) shows both plugins. Register the management plugin on a panel accessible before joining a team. Its callbacks resolve eligible recipients, label member accounts and notify invitees. The sample accepts existing verified accounts. The owner can invite by default. A member can also invite with the scoped `team.invite` permission from `Teams.Access(teamId)`.

The separate team panel uses `.Plugin(new TeamTenant())`. Implement the [user tenant contract](../samples/SampleApp/app/Models/User.cs) and enforce membership in resource policies. The sample retains both the personal `/workspace` panel and the [editorial example](permissions-and-activity.md#editorial).

<a name="views"></a>

## Private table views

Add `.Plugin(new DotBlaze.Panel.SavedFilters.SavedFiltersPlugin())` to a panel. Open a resource list, change the search, filters, sort or visible columns, expand **Saved views**, enter a name and save. Load a view and save under a different name to duplicate it. A default view applies when the list opens without explicit table state. Reset restores the table defaults. Delete removes the saved view.

Each set belongs to the signed-in user, panel, tenant, resource and parent records. A set holds up to 30 views with names up to 60 characters. Saved searches and filters are stored in the application database. Avoid entering secrets.

When the schema version changes or a saved field becomes unavailable, the page explains that the view is outdated. Adjust the table and save again. If another tab has changed the set, reload before editing it.

<a name="settings"></a>

## Typed settings

Define a key, fallback value and validation rule. Omit the scope for an application-wide setting. For a tenant setting, obtain the scope from the authorized context.

```csharp
using DotBlaze.Settings;
using DotBlaze.Tenancy;

var limit = new Setting<int>("notes.limit", 10, n => n is > 0 and <= 100, scope: Tenant.Scope);
var before = await limit.Read();
await limit.Set(25, before.Revision);
var saved = await limit.ReadFresh();
await limit.Reset(saved.Revision);
```

The first read returns revision zero and `Overridden == false`. Reset restores the fallback while retaining a new revision. A stale write throws `StaleSettingException`. Present the latest value for review before retrying. Reads inside a transaction bypass the one-minute cache. Writes invalidate the key after commit. Use a shared cache for cross-process invalidation. Values are serialized as JSON in `app_settings` and are unsuitable for secrets.

Use `await limit.ReadFresh()` when a worker needs the current database value outside a transaction. This call bypasses the cache and leaves any existing cached value unchanged. The [translation example](operations.md#reports-and-translations) uses this behavior to pick up changes made by another process.

<a name="tenancy"></a>

## Tenant context

DotBlaze.Tenancy supports one database with positive numeric tenant IDs. Implement `ITenantOwned` with a `long TenantId` property, include the tenant ID in unique constraints such as a note slug, and call `Tenant.Protect<TeamNote>()` once during provider boot before querying the model. This adds a query scope and guards model creation, updates, deletion and restoration.

For HTTP routes, derive from `TenantMiddleware` and implement `CanAccess` to check the authenticated user's membership. Place that middleware after authentication on a route containing `{tenant}`. Membership is checked before [route model binding](routing.md). For other entry points authorize the tenant first, then run the work inside its context.

```csharp
await Tenant.Run(tenantId, async () =>
{
    await Tenant.Put("latest", noteId, TimeSpan.FromMinutes(5));
    var current = await Tenant.Get<long>("latest");
    var files = await Tenant.Disk("local").Files();
});
```

The context is restored when the operation exits. `Tenant.Id` requires a context. Dispatch jobs within the context so the worker restores it before resolving queued models. Check the actor's current permissions again when the job runs.

The protection applies to scoped model queries and model events. Explicitly constrain raw SQL, `DB.Table`, unscoped queries and writes that bypass events. Use the tenant cache and disk helpers for tenant data. Direct `Cache` and `Storage` calls remain shared. See the [integration tests](../tests/SampleApp.Tests/WorkspaceTest.cs) for isolation across requests and jobs.

<a name="health"></a>

## Health checks

Register probes once during provider boot, as in [SampleApp](../samples/SampleApp/app/Providers/AppServiceProvider.cs).

```csharp
DotBlaze.Health.HealthChecks.Map(details: () => Gate.Allows("health.details"))
    .Database()
    .CacheStore();
```

- `GET /health/live` returns 200 without running dependency checks.
- `GET /health/ready` returns 200 when all required checks pass or 503 on failure or timeout. It exposes only the overall status.
- `GET /health/details` requires authentication and an affirmative authorization callback. It returns check names and boolean outcomes. Omit the callback to leave this route unregistered.

The default timeout is two seconds per check. Register an optional check with `.Add("worker", CheckHeartbeat, TimeSpan.FromSeconds(1), required: false)`, where `CheckHeartbeat` accepts a cancellation token and returns `Task<bool>`. Honor cancellation so timed-out work can stop. An optional failure appears in the details and leaves readiness unchanged. For deployment diagnostics see [doctor](console.md#doctor).
