using DotBlaze.ActivityLog;
using DotBlaze.Permission;
using DotBlaze.Panel.Permission;
using SampleApp.Models;

namespace SampleApp.Editorial;

// Fixed membership for the demo only. Roles are managed independently for each team.
public sealed class EditorialTeam : Model<EditorialTeam>
{
    public long Id { get; set; }
    public string Name { get; set; } = "";
    public long AdminId { get; set; }
    public long EditorId { get; set; }
    public long ReviewerId { get; set; }

    public static string Scope(long id) => Permissions.Identity("editorial", id);
    public static string Subject(long id) => Permissions.Identity("user", id);
    public bool Includes(long id) => id == AdminId || id == EditorId || id == ReviewerId;
    public Permissions Store()
    {
        var keys = new[] { Subject(AdminId), Subject(EditorId), Subject(ReviewerId) };
        return new(Scope(Id), [.. RoleManager.Abilities, "posts.view", "posts.update", "audit.view", "documents.review"],
            key => Task.FromResult(keys.Contains(key)));
    }

    public static async Task<EditorialPost> Seed(string name, long admin, long editor, long reviewer)
    {
        if (new[] { admin, editor, reviewer }.Distinct().Count() != 3) throw new ArgumentException("Choose three different users.");
        var team = new EditorialTeam { Name = name, AdminId = admin, EditorId = editor, ReviewerId = reviewer };
        var post = new EditorialPost { Title = "Shared headline", OwnerId = editor };
        await DB.Transaction(async () =>
        {
            await team.Save();
            var store = team.Store();
            await store.SetRole("admin", store.Codes, 0);
            await store.SetRole("editor", ["posts.view", "posts.update"], 1);
            await store.SetRole("reviewer", ["posts.view", "audit.view", "documents.review"], 2);
            await store.AssignRole(Subject(admin), "admin", 3);
            await store.AssignRole(Subject(reviewer), "reviewer", 4);
            post.TeamId = team.Id;
            await post.Save();
        });
        return post;
    }
}

public sealed class EditorialPost : Model<EditorialPost>, ISoftDeletes
{
    public long Id { get; set; }
    public DateTime? DeletedAt { get; set; }
    public long TeamId { get; set; }
    public EditorialTeam Team { get; set; } = null!;
    public long OwnerId { get; set; }
    [Fillable] public string Title { get; set; } = "";
}

public sealed class EditorialSetup : Command
{
    public override string Signature => "editorial:setup {name} {admin} {editor} {reviewer}";
    public override string Description => "Seed a demo workspace with three existing user IDs.";
    public override async Task<int> Handle()
    {
        if (!long.TryParse(Argument("admin"), out var a) || !long.TryParse(Argument("editor"), out var e)
            || !long.TryParse(Argument("reviewer"), out var r)) return 1;
        var post = await EditorialTeam.Seed(Argument("name")!, a, e, r);
        Info($"/editorial/{post.TeamId}/roles");
        return 0;
    }
}
