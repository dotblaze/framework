namespace SampleApp.Database.Migrations;

[Migration("2026_12_07_000001_create_showcase_tasks_table")]
public class CreateShowcaseTasksTable : Migration
{
    public override void Up() => Schema.Create("showcase_tasks", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained().CascadeOnDelete();
        t.String("title");
        t.String("status").Default("todo");
        t.Text("notes").DefaultSql("('')");
        t.SoftDeletes();
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("showcase_tasks");
}
