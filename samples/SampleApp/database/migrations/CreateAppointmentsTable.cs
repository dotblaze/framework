namespace SampleApp.Database.Migrations;

[Migration("2026_12_09_000002_create_appointments_table")]
public class CreateAppointmentsTable : Migration
{
    public override void Up() => Schema.Create("appointments", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained("users").CascadeOnDelete();
        t.String("title");
        t.DateTime("starts_at");
        t.DateTime("ends_at");
        t.Boolean("all_day").Default(false);
        t.String("room").Default("room-a");
        t.Timestamps();
    });
    public override void Down() => Schema.DropIfExists("appointments");
}
