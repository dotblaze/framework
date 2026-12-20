# Multi-tenancy

Use a tenant-aware panel when the same user can work in more than one team or workspace.

```csharp
panel.Id("workspace").Path("workspace")
    .Access(_ => Task.FromResult(Auth.Check()))
    .Tenant<Team>(ownershipRelationship: "Team", slugAttribute: "Slug")
    .Resources(typeof(ProjectResource));
```

Implement `DotBlaze.Panel.Contracts.IHasTenants` on the authenticated user:

```csharp
public Task<IEnumerable<object>> GetTenants(PanelOptions panel) { /* accessible tenants */ }
public Task<bool> CanAccessTenant(object tenant) { /* current membership check */ }
```

The panel root displays a tenant picker. Resource routes become `/workspace/{tenant}/projects/...`; omit `slugAttribute` to use the tenant's primary key. Every HTTP/Live request rechecks membership. Tenant identity is locked in Live state. `PanelContext.Current.Tenant` and `.TenantKey` expose request-scoped identity; panel definitions and plugins never hold mutable tenant state.

Resources automatically constrain their queries through the mapped belongs-to ownership relationship and force that foreign key on saves. `TenantOwnershipRelationshipName` can override the relationship for one resource. A missing ownership mapping fails closed. Set `IsScopedToTenant => false` only for explicitly global resources with their own query/policy restrictions. Relation managers inherit scope from their authorized parent; attach candidate queries still require explicit restriction. Raw queries in widgets, plugins, custom handlers, or external endpoints are not globally scoped by Panel. Use the current tenant explicitly there.

The sample `/workspace` uses a user's personal workspace as a tenant and demonstrates automatic post ownership, a profile has-many manager, and a plugin. For shared workspaces, see [team management and tenant-aware jobs](workspaces.md). Billing remains application-specific.
