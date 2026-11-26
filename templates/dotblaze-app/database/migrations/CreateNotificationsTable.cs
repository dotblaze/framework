namespace DotBlazeApp.Database.Migrations;

/// <summary>Table for the "database" notification channel.</summary>
[Migration("0001_01_01_000002_create_notifications_table")]
public class CreateNotificationsTable : Migration
{
    public override void Up() => Schema.Create("notifications", t =>
    {
        t.String("id", 36);
        t.String("type");
        t.String("notifiable_type");
        t.String("notifiable_id", 64);
        t.Text("data");
        t.DateTime("read_at").Nullable();
        t.Timestamps();
        t.Primary("id");
        t.Index("notifiable_type", "notifiable_id");
    });

    public override void Down() => Schema.DropIfExists("notifications");
}
