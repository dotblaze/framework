namespace SampleApp.Database.Migrations;

[Migration("2026_12_21_000003_create_team_notes")]
public sealed class CreateTeamNotes : Migration
{
    public override void Up() => Schema.Create("team_notes", t =>
    {
        t.Id();
        t.ForeignId("tenant_id").Constrained("teams");
        t.String("slug", 100);
        t.String("title", 160);
        t.SoftDeletes();
        t.Unique("tenant_id", "slug");
    });
    public override void Down() => Schema.DropIfExists("team_notes");
}
