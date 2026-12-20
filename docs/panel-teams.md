# Teams and invitations

Create a team from the admin panel, invite an existing user and prove that a third party cannot redeem the invitation.

[DotBlaze.Panel.Teams](../src/DotBlaze.Panel.Teams) · [Package directory](package-directory.md)

- [Installation and prerequisites](#setup)
- [Integration steps](#usage)
- [Complete example](#complete-example)
- [API reference](#api)
- [Troubleshooting](#troubleshooting)
- [Verification and related guides](#verification)

<a name="setup"></a>

## Installation and prerequisites

Target .NET 10 and the DotBlaze 1.5.x line used in this checkout. In an application that does not yet reference this package, run the following from its project directory.

```shell
dotnet add package DotBlaze.Panel.Teams
```

Direct project dependencies include [DotBlaze.Panel](../src/DotBlaze.Panel), [DotBlaze.Permission](../src/DotBlaze.Permission), [DotBlaze.Tenancy](../src/DotBlaze.Tenancy). Keep their versions aligned with the host.

Apply team and permission migrations. Register the team management plugin in [AdminPanelProvider](../samples/SampleApp/app/Providers/Panel/AdminPanelProvider.cs) and `TeamTenant` on the [team panel](../samples/SampleApp/app/Workspaces/TeamPanel.cs). Provide recipient lookup, display labels and notification callbacks.

<a name="usage"></a>

## Integration steps

1. Create the team as the owner. Read the persisted ID and revision on the server before sending an invitation.
2. Resolve the recipient to a stable identity. The test reads the invitation from its isolated database to simulate delivery. Never expose a general invitation lookup endpoint.
3. Redeem under the recipient session. After acceptance reload membership for tenant access. Use the latest revision for transfers or removals.

<a name="complete-example"></a>

## Complete example

Add `tests/SampleApp.Tests/PanelTeamsGuideTest.cs` in a checkout of the framework. The [test project](../tests/SampleApp.Tests/SampleApp.Tests.csproj) supplies xUnit and the application references. The [BlogApp fixture](../tests/SampleApp.Tests/HomePageTest.cs) runs the SampleApp host. Leave its providers and routes enabled.

```csharp
using DotBlaze;
using Xunit;
using DotBlaze.Panel.Teams;
using System.Net;

namespace SampleApp.Tests;

[Collection("app")]
public sealed class PanelTeamsGuideTest(BlogApp app) : IClassFixture<BlogApp>
{
    [Fact]
    public async Task Exercise()
    {
        var admin = await app.SignUp("leader@teams.test");
        var member = await app.SignUp("member@teams.test");
        var stranger = await app.SignUp("stranger@teams.test");
        var manager = await LiveDriver.Find(admin, "/admin/teams", "panel::teams");
        (await manager.Set(new { TeamName = "Studio" }, ("CreateTeam", []))).EnsureSuccessStatusCode();
        var id = await app.Run(async () => (await Team.Where(t => t.Name == "Studio").FirstOrFail()).Id);
        var root = $"/work/{id}";
        (await manager.Set(new Dictionary<string, object?> { ["Email.team" + id] = "member@teams.test" }, ("Invite", [id, 1]))).EnsureSuccessStatusCode();
        var invite = await app.Run(async () => (string)(await DB.Table("team_invitations").Where("team_id", id).Value("invitation"))!);
        var outsider = await LiveDriver.Find(stranger, "/admin/teams", "panel::teams");
        Assert.Equal(HttpStatusCode.Forbidden, (await outsider.Call("Accept", id, invite)).StatusCode);
        var receiver = await LiveDriver.Find(member, "/admin/teams", "panel::teams");
        Assert.Contains("Studio", await member.GetStringAsync("/admin/teams"));
        (await receiver.Call("Accept", id, invite)).EnsureSuccessStatusCode();
        Assert.Equal(HttpStatusCode.Forbidden, (await receiver.Call("Accept", id, invite)).StatusCode);
    }
}
```

Run from the repository root after saving the file.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~PanelTeamsGuideTest
```

The outsider receives 403. The intended member sees Studio and accepts once. Replay is denied even from that same account.

<a name="api"></a>

## API reference

Public signatures from `DotBlaze.Panel.Teams`. The linked declarations include implementation details and any additional members.

<a name="api-teammanager"></a>

### [`TeamManager`](../src/DotBlaze.Panel.Teams/TeamManager.cs)

```text
TeamManager(Func<string, Task<IAuthenticatable?>> recipient, Func<string[], Task<Dictionary<string, string>>> labels, Func<IAuthenticatable, Team, Task> notify)
string GetId()
```

<a name="api-teamrow"></a>

### [`TeamRow`](../src/DotBlaze.Panel.Teams/TeamManager.cs)

```text
TeamRow(Team Team, string[] Members, bool CanInvite)
```

<a name="api-teamcomponent"></a>

### [`TeamComponent`](../src/DotBlaze.Panel.Teams/TeamManager.cs)

```text
TeamComponent(PanelRuntime runtime)
Task CreateTeam()
Task Invite(long id, long revision)
Task Accept(long id, string code)
Task Transfer(long id, long revision, string user)
Task Remove(long id, long revision, string user)
```

<a name="api-teamconflictexception"></a>

### [`TeamConflictException`](../src/DotBlaze.Panel.Teams/Teams.cs)

```text
TeamConflictException(string message)
```

<a name="api-teams"></a>

### [`Teams`](../src/DotBlaze.Panel.Teams/Teams.cs)

```text
string Key(IAuthenticatable user)
Task<bool> Contains(long id, string user)
Task<List<Team>> For(IAuthenticatable user)
Task<List<Invitation>> Pending()
Task<long> Create(string name)
Task Invite(long id, long revision, string recipient, Func<Team, Task> notify)
Permissions Access(long teamId)
Task Accept(long id, string code)
Task Transfer(long id, long revision, string successor)
Task Remove(long id, long revision, string target)
```

<a name="api-teamtenant"></a>

### [`TeamTenant`](../src/DotBlaze.Panel.Teams/Teams.cs)

```text
string GetId()
```

<a name="troubleshooting"></a>

## Troubleshooting

- **Invitation rejected.** Check the signed-in identity, team ID, code and whether it has already been consumed.
- **Team conflict.** Reload the current owner, members and revision before another transfer. Keep the team picker consistent with the membership query.

<a name="verification"></a>

## Verification and related guides

Run the existing [regression test](../tests/SampleApp.Tests/WorkspaceTest.cs) from the repository root. This command works independently of the example above.

```shell
dotnet test tests/SampleApp.Tests --filter FullyQualifiedName~WorkspaceTest.Team_invites
```

[Tenant context and isolation](tenancy.md) · [Scoped roles and permissions](permission.md)
