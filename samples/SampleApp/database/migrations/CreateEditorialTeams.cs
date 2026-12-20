namespace SampleApp.Database.Migrations;

[Migration("2026_12_20_000003_create_editorial_teams")]
public sealed class CreateEditorialTeams : Migration
{
    public override void Up()
    {
        Schema.Create("editorial_teams", t =>
        {
            t.Id();
            t.String("name");
            t.ForeignId("admin_id").Constrained("users");
            t.ForeignId("editor_id").Constrained("users");
            t.ForeignId("reviewer_id").Constrained("users");
        });
        Schema.Create("editorial_posts", t =>
        {
            t.Id();
            t.ForeignId("team_id").Constrained("editorial_teams");
            t.ForeignId("owner_id").Constrained("users");
            t.String("title");
            t.SoftDeletes();
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("editorial_posts");
        Schema.DropIfExists("editorial_teams");
    }
}
