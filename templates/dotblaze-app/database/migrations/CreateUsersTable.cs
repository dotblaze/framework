namespace DotBlazeApp.Database.Migrations;

[Migration("0001_01_01_000000_create_users_table")]
public class CreateUsersTable : Migration
{
    public override void Up()
    {
        Schema.Create("users", t =>
        {
            t.Id();
            t.String("name");
            t.String("email").Unique();
            t.DateTime("email_verified_at").Nullable();
            t.String("password");
            t.RememberToken();
            // Two-factor authentication (TwoFactor): the secret and recovery codes are stored encrypted.
            t.Text("two_factor_secret").Nullable();
            t.Text("two_factor_recovery_codes").Nullable();
            t.DateTime("two_factor_confirmed_at").Nullable();
            t.Timestamps();
        });

        Schema.Create("password_reset_tokens", t =>
        {
            t.String("email");
            t.String("token");
            t.DateTime("created_at").Nullable();
            t.Primary("email");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("password_reset_tokens");
        Schema.DropIfExists("users");
    }
}
