namespace DotBlazeApp.Database.Migrations;

/// <summary>Tables for the "database" queue driver and failed jobs.</summary>
[Migration("0001_01_01_000001_create_jobs_table")]
public class CreateJobsTable : Migration
{
    public override void Up()
    {
        Schema.Create("jobs", t =>
        {
            t.Id();
            t.String("queue").Index();
            t.Text("payload");
            t.Integer("attempts");
            t.BigInteger("reserved_at").Nullable();
            t.BigInteger("available_at");
            t.BigInteger("created_at");
        });

        Schema.Create("failed_jobs", t =>
        {
            t.Id();
            t.String("uuid").Unique();
            t.Text("connection");
            t.Text("queue");
            t.Text("payload");
            t.Text("exception");
            t.DateTime("failed_at");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("failed_jobs");
        Schema.DropIfExists("jobs");
    }
}
