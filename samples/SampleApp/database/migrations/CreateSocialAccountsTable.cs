namespace SampleApp.Database.Migrations;

/// <summary>The provider accounts users log in with (SocialiteController).</summary>
[Migration("0001_01_01_000005_create_social_accounts_table")]
public class CreateSocialAccountsTable : Migration
{
    public override void Up()
    {
        Schema.Create("social_accounts", t =>
        {
            t.Id();
            t.ForeignId("user_id").Constrained("users").CascadeOnDelete();
            t.String("provider", 50);
            t.String("provider_id", 191);
            t.Timestamps();
            t.Unique("provider", "provider_id");
        });
    }

    public override void Down() => Schema.DropIfExists("social_accounts");
}
