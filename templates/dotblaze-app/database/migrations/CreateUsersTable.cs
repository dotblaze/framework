namespace DotBlazeApp.Database.Migrations;

[Migration("0001_01_01_000000_create_users_table")]
public class CreateUsersTable : Migration
{
    public override void Up() => Schema.Create("users", t =>
    {
        t.Id();
        t.String("name");
        t.String("email").Unique();
        t.String("password");
        t.Timestamps();
    });

    public override void Down() => Schema.DropIfExists("users");
}
