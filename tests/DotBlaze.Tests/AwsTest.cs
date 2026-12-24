using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SimpleEmailV2;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

/// <summary>The SQS queue and SES mailer against Moto, the AWS stand-in that also serves the S3 test.</summary>
[Collection("database")]
public class AwsTest
{
    static string Endpoint => Environment.GetEnvironmentVariable("DOTBLAZE_TEST_S3_ENDPOINT")!;

    static async Task<(TestApp App, AmazonSQSClient Sqs, string Queue)> Create(string suffix = "", Dictionary<string, string?>? more = null)
    {
        var queue = $"jobs-{Guid.NewGuid():N}";
        var sqs = new AmazonSQSClient(new BasicAWSCredentials("test", "test"), new AmazonSQSConfig { ServiceURL = Endpoint, AuthenticationRegion = "us-east-1" });
        await sqs.CreateQueueAsync(new Amazon.SQS.Model.CreateQueueRequest(queue + suffix) { Attributes = suffix == ".fifo" ? new() { ["FifoQueue"] = "true" } : [] });
        var settings = new Dictionary<string, string?>
        {
            ["queue:default"] = "sqs", ["queue:connections:sqs:driver"] = "sqs", ["queue:connections:sqs:key"] = "test", ["queue:connections:sqs:secret"] = "test",
            ["queue:connections:sqs:endpoint"] = Endpoint, ["queue:connections:sqs:queue"] = queue + suffix,
        };
        foreach (var (k, v) in more ?? []) settings[k] = v;
        return (await TestApp.Create(settings), sqs, queue + suffix);
    }

    static IWorkableQueue Driver() => ((QueueManager)ServiceScope.Current.GetRequiredService<IQueue>()).Workable();

    [IntegrationFact("DOTBLAZE_TEST_S3_ENDPOINT")]
    public async Task Jobs_run_from_sqs_and_come_back_until_they_are_deleted()
    {
        var (app, _, queue) = await Create();
        await app.Run(async () =>
        {
            await Mail.To("ali@example.test").Queue(new WelcomeMail { Member = await Member.Create(new { Name = "Ali", Email = "ali@example.test", Password = "x" }) });
            Assert.Equal(1, await Driver().Size(queue));
        });
        Assert.True(await app.Services.GetRequiredService<Worker>().RunNext(queue));
        Assert.Single(app.Services.GetRequiredService<ArrayTransport>().Messages);
        Assert.False(await app.Services.GetRequiredService<Worker>().RunNext(queue));

        await app.Run(async () =>
        {
            var driver = Driver();
            await driver.Push("payload", queue, null);
            var first = await driver.Pop(queue);
            Assert.Equal(("payload", 1), (first!.Payload, first.Attempts));
            Assert.Null(await driver.Pop(queue));   // hidden while it runs
            await driver.Release(first, 0);
            var second = await driver.Pop(queue);
            Assert.Equal((first.Id, 2), (second!.Id, second.Attempts));
            await driver.Delete(second);
            Assert.Equal(0, await driver.Size(queue));

            await driver.Push("later", queue, TimeSpan.FromMinutes(5));
            Assert.Null(await driver.Pop(queue));
            await Assert.ThrowsAsync<NotSupportedException>(() => driver.Push("too late", queue, TimeSpan.FromMinutes(16)));
            Assert.Equal(1, await driver.Clear(queue));
            Assert.Equal(0, await driver.Size(queue));
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_S3_ENDPOINT")]
    public async Task Fifo_queues_keep_the_order_and_a_job_is_visible_again_after_retry_after()
    {
        var (app, _, queue) = await Create(".fifo", new() { ["queue:connections:sqs:retry_after"] = "2" });
        await app.Run(async () =>
        {
            var driver = Driver();
            foreach (var payload in new[] { "a", "b", "b" }) await driver.Push(payload, queue, null);   // equal jobs are not dropped
            await Assert.ThrowsAsync<NotSupportedException>(() => driver.Push("x", queue, TimeSpan.FromSeconds(1)));
            var a = await driver.Pop(queue);
            Assert.Equal("a", a!.Payload);
            await Task.Delay(2500);
            a = await driver.Pop(queue);   // its worker died
            Assert.Equal(("a", 2), (a!.Payload, a.Attempts));
            await driver.Delete(a);
            foreach (var _ in new[] { 1, 2 })
            {
                var b = await driver.Pop(queue);
                Assert.Equal("b", b!.Payload);
                await driver.Delete(b);
            }
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_S3_ENDPOINT")]
    public async Task Prefix_and_suffix_name_the_queue_url()
    {
        var (app, _, _) = await Create(more: new() { ["queue:connections:sqs:prefix"] = "https://sqs.example.test/123/", ["queue:connections:sqs:suffix"] = "-staging" });
        await app.Run(async () =>
        {
            var driver = (Drivers.SqsQueue)Driver();
            Assert.Equal("https://sqs.example.test/123/mail-staging", await driver.Url("mail"));
            Assert.Equal("https://sqs.example.test/123/mail-staging.fifo", await driver.Url("mail.fifo"));
            Assert.Equal("https://other.example.test/q", await driver.Url("https://other.example.test/q"));
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_S3_ENDPOINT")]
    public async Task Ses_sends_the_raw_message_without_the_bcc_header()
    {
        var from = $"{Guid.NewGuid():N}@example.test";
        using var ses = new AmazonSimpleEmailServiceV2Client(new BasicAWSCredentials("test", "test"), new AmazonSimpleEmailServiceV2Config { ServiceURL = Endpoint, AuthenticationRegion = "us-east-1" });
        await ses.CreateEmailIdentityAsync(new() { EmailIdentity = from });
        var app = await TestApp.Create(new()
        {
            ["mail:default"] = "ses", ["mail:from:address"] = from, ["services:ses:key"] = "test", ["services:ses:secret"] = "test", ["services:ses:endpoint"] = Endpoint,
        });
        await app.Run(() => Facade.Resolve<IMailer>().SendMessage(new MailMessage().Subject("Héllo").Text("body").Bcc("hidden@example.test").Metadata("order", 7), new([new("a@example.test")], [], [])));

        using var http = new HttpClient();
        var data = System.Text.Json.Nodes.JsonNode.Parse(await http.GetStringAsync($"{Endpoint}/moto-api/data.json"))!;
        var sent = Assert.Single(data["ses"]!["RawMessage"]!.AsArray(), m => m!["source"]!.ToString().Contains(from))!;
        Assert.Contains("hidden@example.test", sent["destinations"]!.ToJsonString());
        Assert.DoesNotContain("hidden@example.test", sent["raw_data"]!.ToString());
        Assert.DoesNotContain("X-Metadata", sent["raw_data"]!.ToString());
        Assert.Contains("Subject: ", sent["raw_data"]!.ToString());
    }
}
