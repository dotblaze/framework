namespace SampleApp.Database.Migrations;

[Migration("2026_12_09_000001_create_map_locations_table")]
public class CreateMapLocationsTable : Migration
{
    public override void Up() => Schema.Create("map_locations", t =>
    {
        t.Id();
        t.ForeignId("user_id").Constrained("users").CascadeOnDelete();
        t.String("name");
        t.String("address").Nullable();
        t.Text("location").Nullable();
        t.Text("meeting_point").Nullable();
        t.Text("service_area").Nullable();
        t.Timestamps();
    });
    public override void Down() => Schema.DropIfExists("map_locations");
}
