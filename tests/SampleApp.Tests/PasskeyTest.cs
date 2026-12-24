using System.Formats.Cbor;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using DotBlaze;
using DotBlaze.Passkeys;
using DotBlaze.Testing;
using SampleApp.Models;

namespace SampleApp.Tests;

public sealed class PasskeyApp : BlogApp
{
    protected override void ConfigureWebHost(Microsoft.AspNetCore.Hosting.IWebHostBuilder builder)
    {
        base.ConfigureWebHost(builder);
        builder.UseSetting("app:url", "https://blog.test");
    }
}

/// <summary>A device with one passkey (ES256), as the browser would answer for it.</summary>
sealed class FakeAuthenticator(string origin = "https://blog.test")
{
    readonly ECDsa key = ECDsa.Create(ECCurve.NamedCurves.nistP256);
    readonly byte[] id = RandomNumberGenerator.GetBytes(32);
    byte[] handle = [];
    public uint Count = 1;
    public bool Verified = true;

    static string Encode(byte[] bytes) => Convert.ToBase64String(bytes).TrimEnd('=').Replace('+', '-').Replace('/', '_');
    static byte[] Decode(string text) => Convert.FromBase64String(text.Replace('-', '+').Replace('_', '/').PadRight((text.Length + 3) / 4 * 4, '='));

    byte[] Data(string rpId, bool attested)
    {
        var counter = BitConverter.GetBytes(Count++);
        Array.Reverse(counter);
        byte[] data = [.. SHA256.HashData(Encoding.UTF8.GetBytes(rpId)), (byte)(1 | (Verified ? 4 : 0) | (attested ? 64 : 0)), .. counter];
        if (!attested) return data;
        var point = key.ExportParameters(false).Q;
        var cbor = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cbor.WriteStartMap(5);
        cbor.WriteInt32(1); cbor.WriteInt32(2);
        cbor.WriteInt32(3); cbor.WriteInt32(-7);
        cbor.WriteInt32(-1); cbor.WriteInt32(1);
        cbor.WriteInt32(-2); cbor.WriteByteString(point.X!);
        cbor.WriteInt32(-3); cbor.WriteByteString(point.Y!);
        cbor.WriteEndMap();
        return [.. data, .. new byte[16], 0, 32, .. id, .. cbor.Encode()];
    }

    byte[] Client(string type, JsonNode options) =>
        JsonSerializer.SerializeToUtf8Bytes(new { type, challenge = (string)options["challenge"]!, origin, crossOrigin = false });

    object Answer(object response) => new { id = Encode(id), rawId = Encode(id), type = "public-key", clientExtensionResults = new { }, response };

    public object Create(JsonNode options)
    {
        handle = Decode((string)options["user"]!["id"]!);
        var cbor = new CborWriter(CborConformanceMode.Ctap2Canonical);
        cbor.WriteStartMap(3);
        cbor.WriteTextString("fmt"); cbor.WriteTextString("none");
        cbor.WriteTextString("attStmt"); cbor.WriteStartMap(0); cbor.WriteEndMap();
        cbor.WriteTextString("authData"); cbor.WriteByteString(Data((string)options["rp"]!["id"]!, true));
        cbor.WriteEndMap();
        return Answer(new { attestationObject = Encode(cbor.Encode()), clientDataJSON = Encode(Client("webauthn.create", options)), transports = new[] { "internal" } });
    }

    public object Get(JsonNode options, bool withHandle = true)
    {
        var (data, client) = (Data((string)options["rpId"]!, false), Client("webauthn.get", options));
        var signature = key.SignData([.. data, .. SHA256.HashData(client)], HashAlgorithmName.SHA256, DSASignatureFormat.Rfc3279DerSequence);
        return Answer(new { authenticatorData = Encode(data), clientDataJSON = Encode(client), signature = Encode(signature), userHandle = withHandle ? Encode(handle) : null });
    }
}

[Collection("app")]
public class PasskeyTest(PasskeyApp app) : IClassFixture<PasskeyApp>
{
    async Task<(User User, TestClient Client, FakeAuthenticator Device)> Registered()
    {
        await app.Run(() => Cache.Flush());
        var user = await app.Run(() => User.Factory().Set(new { Password = "secret-password" }).Create());
        var client = app.Client().ActingAs(user);
        (await client.GetJson("/user/passkeys/options")).AssertStatus(423);
        (await client.Post("/confirm-password", new { password = "secret-password" })).AssertRedirect();
        var device = new FakeAuthenticator();
        (await Add(client, device)).AssertOk();
        return (user, client, device);
    }

    static async Task<TestResponse> Add(TestClient client, FakeAuthenticator device, string name = "Phone")
    {
        var options = (await client.GetJson("/user/passkeys/options")).AssertOk().Json()!;
        return await client.PostJson("/user/passkeys", new { name, credential = device.Create(options) });
    }

    static async Task<JsonNode> Options(TestClient client, string page = "/passkeys/login/options") => (await client.GetJson(page)).AssertOk().Json()!;

    [Fact]
    public async Task A_passkey_registers_logs_in_and_confirms_the_password()
    {
        var (user, client, device) = await Registered();
        var saved = await app.Run(async () => (await Passkeys.For(user)).Single());
        Assert.Equal("Phone", saved.Name);
        // The same device again, or no name.
        (await Add(client, device)).AssertStatus(422);
        (await Add(client, new FakeAuthenticator(), " ")).AssertStatus(422);

        var guest = app.Client();
        (await guest.Get("/settings")).AssertRedirect("/login");
        var login = (await guest.PostJson("/passkeys/login", new { credential = device.Get(await Options(guest)) })).AssertOk();
        Assert.Equal("/settings", (string)login.Json()!["redirect"]!);
        (await guest.Get("/posts")).AssertOk();

        // Logging in is not confirming.
        (await guest.Get("/settings")).AssertRedirect("/confirm-password");
        var confirm = await Options(guest, "/passkeys/confirm/options");
        Assert.Single(confirm["allowCredentials"]!.AsArray());
        (await guest.PostJson("/passkeys/confirm", new { credential = device.Get(confirm) })).AssertOk();
        (await guest.Get("/settings")).AssertOk().AssertSee("Phone");

        (await guest.Delete($"/user/passkeys/{saved.Id}")).AssertRedirect();
        var after = app.Client();
        (await after.PostJson("/passkeys/login", new { credential = device.Get(await Options(after)) })).AssertStatus(422);
    }

    [Fact]
    public async Task Forged_replayed_and_foreign_answers_are_refused()
    {
        var (user, client, device) = await Registered();
        var guest = app.Client();

        async Task Refused(object credential) => (await guest.PostJson("/passkeys/login", new { credential })).AssertStatus(422);

        // No challenge, another session's challenge, and a used one.
        var foreign = await Options(app.Client());
        await Refused(device.Get(foreign));
        await Options(guest);
        await Refused(device.Get(foreign));
        var options = await Options(guest);
        var answer = device.Get(options);
        Assert.Equal(200, (int)(await guest.PostJson("/passkeys/login", new { credential = answer })).Response.StatusCode);
        (await guest.Post("/logout")).AssertRedirect();
        await Refused(answer);

        // Not verified by the device, no user handle, a counter that went back, and garbage.
        device.Verified = false;
        await Refused(device.Get(await Options(guest)));
        device.Verified = true;
        await Refused(device.Get(await Options(guest), withHandle: false));
        device.Count = 1;
        await Refused(device.Get(await Options(guest)));
        await Options(guest);
        await Refused(new { id = "x" });
        await Refused("nothing");
        await Refused(new FakeAuthenticator().Get(await Options(guest)));

        // Another user cannot confirm with it, nor delete it.
        device.Count = 100;
        var other = await app.Run(() => User.Factory().Set(new { Password = "secret-password" }).Create());
        var intruder = app.Client().ActingAs(other);
        (await intruder.PostJson("/passkeys/confirm", new { credential = device.Get(await Options(intruder, "/passkeys/confirm/options")) })).AssertStatus(422);
        (await intruder.Post("/confirm-password", new { password = "secret-password" })).AssertRedirect();
        var id = await app.Run(async () => (await Passkeys.For(user)).Single().Id);
        (await intruder.Delete($"/user/passkeys/{id}")).AssertStatus(404);
        // A login answer does not confirm.
        await app.Run(() => Cache.Flush());
        (await client.PostJson("/passkeys/confirm", new { credential = device.Get(foreign) })).AssertStatus(422);
    }

    [Fact]
    public async Task Another_origin_is_refused()
    {
        var (_, client, _) = await Registered();
        (await Add(client, new FakeAuthenticator("https://evil.test"))).AssertStatus(422);
    }

    [Fact]
    public async Task The_script_is_served_with_an_etag()
    {
        var response = await app.Client().Get("/_dotblaze/passkeys.js");
        response.AssertOk().AssertSee("window.Passkeys");
        Assert.NotNull(response.Response.Headers.ETag);
    }
}
