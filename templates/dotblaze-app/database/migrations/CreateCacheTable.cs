namespace DotBlazeApp.Database.Migrations;

/// <summary>Tables for the "database" cache store (shared by every server without Redis).</summary>
[Migration("0001_01_01_000004_create_cache_table")]
public class CreateCacheTable : Migration
{
    public override void Up()
    {
        Schema.Create("cache", t =>
        {
            t.String("key");
            t.Text("value");
            t.BigInteger("expiration").Index();
            t.Primary("key");
        });

        Schema.Create("cache_locks", t =>
        {
            t.String("key");
            t.String("owner");
            t.BigInteger("expiration").Index();
            t.Primary("key");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("cache_locks");
        Schema.DropIfExists("cache");
    }
}
