using System.Security.Cryptography;

namespace DotBlaze.Tests;

/// <summary>The Azure and SFTP disks against real servers (Azurite and OpenSSH, see CI).</summary>
[Collection("database")]
public class RemoteDisksTest
{
    // Azurite's published development account.
    const string AzureKey = "Eby8vdM02xNOcqFlqUwJPLlmEtlCDXJ1OUzFT50uSRZ6IFsuFq2UVErCz4I6tq/K1SZFPTOtr/KBHBeksoGMGw==";

    static Dictionary<string, string?> Disk(string driver, params (string Key, string? Value)[] settings) =>
        settings.Append(("driver", driver)).ToDictionary(s => $"filesystems:disks:remote:{s.Item1}", s => s.Item2);

    [IntegrationFact("DOTBLAZE_TEST_AZURITE")]
    public async Task Azure_disk_against_azurite()
    {
        var endpoint = Environment.GetEnvironmentVariable("DOTBLAZE_TEST_AZURITE")! + "/devstoreaccount1";
        await new Azure.Storage.Blobs.BlobContainerClient(new Uri(endpoint + "/dotblaze"), new Azure.Storage.StorageSharedKeyCredential("devstoreaccount1", AzureKey)).CreateIfNotExistsAsync();
        var root = Guid.NewGuid().ToString("N");
        var app = await TestApp.Create(Disk("azure", ("account", "devstoreaccount1"), ("key", AzureKey), ("endpoint", endpoint), ("container", "dotblaze"), ("root", $"/{root}/")));
        await app.Run(async () =>
        {
            var disk = Storage.Disk("remote");
            await StorageTest.Files_can_be_moved_listed_and_described(disk, visibilities: false);

            const string path = "docs/hello world #1.txt";
            await disk.Put(path, "hi");
            Assert.Equal(2, await disk.Size(path));
            Assert.Equal($"{endpoint}/dotblaze/{root}/docs/hello%20world%20%231.txt", disk.Url(path));
            using var http = new HttpClient();
            Assert.False((await http.GetAsync(disk.Url(path))).IsSuccessStatusCode);   // the container is private
            Assert.Equal("hi", await http.GetStringAsync(disk.TemporaryUrl(path, TimeSpan.FromMinutes(5))));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Get("../other/file.txt"));
            await disk.DeleteDirectory("docs");
        });
    }

    static (string Host, string Port) Sftp => Environment.GetEnvironmentVariable("DOTBLAZE_TEST_SFTP")!.Split(':') is [var host, var port] ? (host, port) : default;

    [IntegrationFact("DOTBLAZE_TEST_SFTP")]
    public async Task Sftp_disk_against_openssh()
    {
        var root = $"/upload/{Guid.NewGuid():N}";
        var app = await TestApp.Create(Disk("sftp", ("host", Sftp.Host), ("port", Sftp.Port), ("username", "dotblaze"), ("password", "secret"), ("root", root), ("url", "https://files.example.test/")));
        await app.Run(async () =>
        {
            var disk = Storage.Disk("remote");
            await StorageTest.Files_can_be_moved_listed_and_described(disk);

            var bytes = RandomNumberGenerator.GetBytes(300_000);   // more than one SFTP packet
            await disk.Put("big/data.bin", bytes);
            await using (var stream = await disk.ReadStream("big/data.bin"))
            {
                var copy = new MemoryStream();
                await stream.CopyToAsync(copy);
                Assert.Equal(bytes, copy.ToArray());
            }
            await disk.Put("big/data.bin", "short");   // a shorter file leaves nothing of the old one
            Assert.Equal(5, await disk.Size("big/data.bin"));
            await Task.WhenAll(Enumerable.Range(0, 10).Select(i => disk.Put($"many/{i}/file.txt", i.ToString())));
            Assert.Equal(10, (await disk.AllFiles("many")).Count);

            await disk.MakeDirectory("empty/inside");
            Assert.Equal(["empty/inside"], await disk.Directories("empty"));
            Assert.Equal("https://files.example.test/a%20b.txt", disk.Url("a b.txt"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Get("../../etc/passwd"));
            await Assert.ThrowsAsync<UnauthorizedAccessException>(() => disk.Put("a/../../x", "x"));
            await Assert.ThrowsAsync<ArgumentException>(() => disk.DeleteDirectory("big/.."));
        });
    }

    [IntegrationFact("DOTBLAZE_TEST_SFTP")]
    public async Task Sftp_disk_refuses_a_server_with_another_key()
    {
        string? actual = null;
        using (var probe = new Renci.SshNet.SftpClient(Sftp.Host, int.Parse(Sftp.Port), "dotblaze", "secret"))
        {
            probe.HostKeyReceived += (_, e) => actual = e.FingerPrintSHA256;
            probe.Connect();
        }
        async Task<bool> Connects(string fingerprint)
        {
            var app = await TestApp.Create(Disk("sftp", ("host", Sftp.Host), ("port", Sftp.Port), ("username", "dotblaze"), ("password", "secret"), ("root", "/upload"), ("host_fingerprint", fingerprint)));
            return await app.Run(async () => { await Storage.Disk("remote").Files(); return true; });
        }
        Assert.True(await Connects("SHA256:" + actual));
        var error = await Assert.ThrowsAsync<Renci.SshNet.Common.SshConnectionException>(() => Connects("SHA256:" + Convert.ToBase64String(new byte[32])));
        Assert.Contains(actual!, error.Message);
    }
}
