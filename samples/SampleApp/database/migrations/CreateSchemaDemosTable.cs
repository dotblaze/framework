namespace SampleApp.Database.Migrations;

[Migration("2026_12_07_000010_create_schema_demos_table")]
public class CreateSchemaDemosTable : Migration
{
    public override void Up() => Schema.Create("schema_demos", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained().CascadeOnDelete();
        t.String("name");
        t.String("email");
        t.String("status").Default("draft");
        t.Boolean("is_featured").Default(false);
        t.Decimal("price", 10, 2).Default(0);
        t.String("color", 32).Default("#f59e0b");
        t.String("website").Nullable();
        t.String("tags", 500).Default("");
        t.Text("bio").Nullable();
        t.Text("settings").DefaultSql("('{}')");
        t.Text("payload").DefaultSql("('{}')");
        t.Text("milestones").DefaultSql("('[]')");
        t.String("avatar_url", 500).Nullable();
        t.DateTime("launched_at").Nullable();
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("schema_demos");
}
