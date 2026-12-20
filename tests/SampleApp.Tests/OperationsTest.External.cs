using Amazon.S3;
using DotBlaze.AI.Panel;
using DotBlaze;
using DotBlaze.Backup;

namespace SampleApp.Tests;

public sealed partial class OperationsTest
{
    sealed class LiveProviderFactAttribute : FactAttribute
    {
        public LiveProviderFactAttribute(string flag, string required)
        {
            if (Environment.GetEnvironmentVariable(flag) != "1" || string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(required)))
                Skip = $"Requires {flag}=1 and {required}.";
        }
    }

    [LiveProviderFact("DOTBLAZE_LIVE_AI", "OPENAI_API_KEY")]
    public Task Live_provider_summarizes_synthetic_titles() => app.Run(async () =>
    {
        var reader = new Reader("demo", () => Task.FromResult(true),
            _ => Task.FromResult<IEnumerable<Source>>([new("demo", "Stationery invoice", "/invoice/1")]),
            async prompt => (await Ai.Agent("Summarize in one sentence.").Prompt(prompt, provider: "openai",
                model: Environment.GetEnvironmentVariable("DOTBLAZE_LIVE_OPENAI_MODEL") ?? "gpt-4.1-mini")).Text);
        var answer = await reader.Ask("invoice");
        Assert.False(string.IsNullOrWhiteSpace(answer.Text));
        Assert.Equal("/invoice/1", Assert.Single(answer.Links));
    });

    [LiveProviderFact("DBZ_LIVE_S3", "DBZ_RESTORE_TEST_BUCKET")]
    public async Task Private_cloud_replica_round_trip()
    {
        using var dir = new Scratch();
        var disk = Directory.CreateDirectory(Path.Combine(dir.Path, "files")).FullName;
        using var dump = new MemoryStream("synthetic database"u8.ToArray());
        var archive = Snapshot.FromDump(dump, disk, Path.Combine(dir.Path, "archive"));
        using var client = new AmazonS3Client();
        var store = new DotBlaze.Drivers.S3Filesystem(client, Environment.GetEnvironmentVariable("DBZ_RESTORE_TEST_BUCKET")!,
            "dotblaze-tests", null, null, false, client.Config.RegionEndpoint.SystemName);
        var receipt = await Replica.Upload(archive, store);
        try
        {
            var restored = Path.Combine(dir.Path, "restored");
            await Replica.Restore(receipt, store, restored);
            Snapshot.Verify(restored);
            Assert.Equal("synthetic database", File.ReadAllText(Path.Combine(restored, "database.dump")));
        }
        finally { await store.Delete($"backups/{receipt.Id}.zip"); }
    }
}
