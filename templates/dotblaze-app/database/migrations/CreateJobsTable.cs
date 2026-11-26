namespace DotBlazeApp.Database.Migrations;

/// <summary>Tables for the "database" queue driver, failed jobs, and job batches.</summary>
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

        Schema.Create("job_batches", t =>
        {
            t.String("id", 36);
            t.String("name");
            t.Integer("total_jobs");
            t.Integer("pending_jobs");
            t.Integer("failed_jobs");
            t.Text("failed_job_ids");
            t.Text("options");
            t.BigInteger("cancelled_at").Nullable();
            t.BigInteger("created_at");
            t.BigInteger("finished_at").Nullable();
            t.Primary("id");
        });
    }

    public override void Down()
    {
        Schema.DropIfExists("job_batches");
        Schema.DropIfExists("failed_jobs");
        Schema.DropIfExists("jobs");
    }
}
