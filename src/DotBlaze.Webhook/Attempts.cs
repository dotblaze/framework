namespace DotBlaze.Webhook;

[Migration("2026_12_23_000001_webhook_attempts")]
public sealed class AttemptMigration : Migration
{
    public override void Up() => Schema.Create("webhook_attempts", t =>
    {
        t.Id(); t.BigInteger("delivery_id"); t.Integer("attempt"); t.String("result", 32);
        t.BigInteger("started"); t.Unique("delivery_id", "attempt");
    });
    public override void Down() => Schema.DropIfExists("webhook_attempts");
}

public sealed class Attempt
{
    public long DeliveryId { get; set; }
    public int AttemptNumber { get; set; }
    public string Result { get; set; } = "";
    public long Started { get; set; }
}
