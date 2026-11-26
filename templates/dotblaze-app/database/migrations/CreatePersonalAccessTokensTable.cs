namespace DotBlazeApp.Database.Migrations;

/// <summary>API tokens (user.CreateToken(...)); only a hash of each token is stored.</summary>
[Migration("0001_01_01_000003_create_personal_access_tokens_table")]
public class CreatePersonalAccessTokensTable : Migration
{
    public override void Up()
    {
        Schema.Create("personal_access_tokens", t =>
        {
            t.Id();
            t.String("tokenable_type");
            t.String("tokenable_id", 64);
            t.String("name");
            t.String("token", 64).Unique();
            t.Text("abilities").Nullable();
            t.DateTime("last_used_at").Nullable();
            t.DateTime("expires_at").Nullable().Index();
            t.Timestamps();
            t.Index("tokenable_type", "tokenable_id");
        });
    }

    public override void Down() => Schema.DropIfExists("personal_access_tokens");
}
