namespace DotBlazeApp.Database.Migrations;

[Migration("0001_01_01_000006_create_sessions_table")]
public class CreateSessionsTable : Migration
{
    public override void Up() => Schema.Create("sessions", t =>
    {
        t.String("id", 40);
        t.Primary("id");
        t.String("user_id").Nullable().Index();
        t.String("ip_address", 45).Nullable();
        t.Text("user_agent").Nullable();
        t.Text("payload");
        t.BigInteger("last_activity").Index();
    });

    public override void Down() => Schema.DropIfExists("sessions");
}
