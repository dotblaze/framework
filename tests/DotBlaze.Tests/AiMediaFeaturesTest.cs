using System.Net;
using System.Text;
using System.Text.Json;
using DotBlaze.ArtificialIntelligence;
using Microsoft.Extensions.AI;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace DotBlaze.Tests;

public partial class AiProviderTest
{
    sealed class BlockedBody : Stream
    {
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
        public override async ValueTask<int> ReadAsync(Memory<byte> buffer, CancellationToken cancellationToken = default)
        {
            await Task.Delay(Timeout.InfiniteTimeSpan, cancellationToken);
            return 0;
        }
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Theory]
    [InlineData("embeddings")]
    [InlineData("audio")]
    [InlineData("files")]
    public async Task Generation_timeout_covers_the_body_for_JSON_and_binary_responses(string operation)
    {
        using var http = new HttpStub(_ => new(HttpStatusCode.OK) { Content = new StreamContent(new BlockedBody()) })
            { Timeout = TimeSpan.FromMilliseconds(50) };
        var ai = Manager(http);
        Task call = operation switch
        {
            "embeddings" => ai.Generate(new GenerateEmbeddings(["hello"])),
            "audio" => ai.Generate(new GenerateSpeech("hello")),
            _ => ai.Generate(new DownloadAiFile("file-1")),
        };
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => call.WaitAsync(TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task Media_body_timeout_fails_over_but_caller_cancellation_does_not()
    {
        using var http = new HttpStub(r => r.Uri.Host == "local.test"
            ? new(HttpStatusCode.OK) { Content = new StreamContent(new BlockedBody()) }
            : Json("""{"data":[{"index":0,"embedding":[0.1]}]}""")) { Timeout = TimeSpan.FromMilliseconds(50) };
        var ai = Manager(http);
        var result = await ai.Generate(new GenerateEmbeddings(["hello"]), new(Failover: [new("backup")])).WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal("backup", result.Provider);
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => ai.Generate(new GenerateEmbeddings(["cancel"]), new(Failover: [new("backup")]), cancel.Token));
        Assert.Equal(2, http.Requests.Count);
    }

    [Fact]
    public async Task Every_generation_endpoint_receives_configured_provider_headers()
    {
        using var http = new HttpStub(r =>
        {
            Assert.Equal("team-a", r.Headers["X-Tenant"]);
            return r.Uri.AbsolutePath switch
            {
                "/v1/images/generations" => Json("""{"data":[{"b64_json":"AQI="}]}"""),
                "/v1/audio/speech" => new(HttpStatusCode.OK) { Content = new ByteArrayContent([1, 2]) },
                "/v1/audio/transcriptions" => Json("""{"text":"hi"}"""),
                "/v1/embeddings" => Json("""{"data":[{"index":0,"embedding":[0.1]}]}"""),
                "/v1/files" => Json("""{"id":"f","filename":"f.txt","bytes":1,"purpose":"assistants"}"""),
                "/v1/vector_stores" => Json("""{"id":"s","name":"s","status":"completed"}"""),
                _ => throw new InvalidOperationException(),
            };
        });
        var ai = Manager(http);
        await ai.Generate(new GenerateImages("image"));
        await ai.Generate(new GenerateSpeech("audio"));
        await ai.Generate(new TranscribeAudio([1], "f.wav"));
        await ai.Generate(new GenerateEmbeddings(["embedding"]));
        await ai.Generate(new UploadAiFile([1], "f.txt"));
        await ai.Generate(new CreateVectorStore("s"));
        Assert.Equal(6, http.Requests.Count);
    }

    [Fact]
    public async Task Image_edits_diarization_and_vector_metadata_use_provider_wire_formats()
    {
        using var http = new HttpStub(r => r.Uri.AbsolutePath switch
        {
            "/v1/images/edits" => Json("""{"data":[{"b64_json":"AQI="}]}"""),
            "/v1/audio/transcriptions" => Json("""{"text":"Hello there","segments":[{"speaker":"A","text":"Hello","start":0,"end":1},{"speaker":"B","text":"there","start":1,"end":2}]}"""),
            "/v1/vector_stores/s/files" => Json("""{"id":"f","status":"in_progress"}"""),
            "/v1/vector_stores/s/search" => Json("""{"data":[]}"""),
            _ => throw new InvalidOperationException(),
        });
        var ai = Manager(http);
        await ai.Generate(new GenerateImages("edit") { Attachments = [new DataContent(new byte[] { 1, 2 }, "image/png") { Name = "ref.png" }] });
        var transcript = await ai.Generate(new TranscribeSpeakers([1, 2], "meeting.wav"), new(Model: "gpt-4o-transcribe-diarize"));
        await ai.Generate(new AddVectorStoreFile("s", "f") { Attributes = new Dictionary<string, object> { ["tenant"] = "a" } });
        await ai.Generate(new SearchVectorStore("s", "q") { Filter = new("tenant", "a") });
        Assert.Contains("image[]", http.Requests[0].Body);
        Assert.Contains("image/png", http.Requests[0].Body);
        Assert.Contains("ref.png", http.Requests[0].Body);
        Assert.Contains("diarized_json", http.Requests[1].Body);
        Assert.Contains("chunking_strategy", http.Requests[1].Body);
        Assert.Equal("B", transcript.Value.Segments[1].Speaker);
        using var added = JsonDocument.Parse(http.Requests[2].Body);
        Assert.Equal("a", added.RootElement.GetProperty("attributes").GetProperty("tenant").GetString());
        using var search = JsonDocument.Parse(http.Requests[3].Body);
        Assert.Equal("eq", search.RootElement.GetProperty("filters").GetProperty("type").GetString());
        await Assert.ThrowsAsync<ArgumentException>(() => ai.Generate(new SearchVectorStore("s", "q") { Filter = new("tenant", new[] { 1 }) }));
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task File_provider_options_override_purpose_and_encode_nested_multipart_fields()
    {
        using var http = new HttpStub(_ => Json("""{"id":"f","filename":"notes.txt","bytes":5,"purpose":"fine-tune"}"""));
        var ai = Manager(http);
        await ai.Generate(new UploadAiFile(Encoding.UTF8.GetBytes("hello"), "notes.txt")
        {
            ProviderOptions = new Dictionary<string, object?>
            {
                ["purpose"] = "fine-tune",
                ["expires_after"] = new Dictionary<string, object?> { ["anchor"] = "created_at", ["seconds"] = 3600 },
                ["tags"] = new[] { "one", "two" }, ["enabled"] = true, ["weight"] = 1.5m, ["optional"] = null,
            },
        });
        var body = Assert.Single(http.Requests).Body;
        Assert.Contains("name=purpose\r\n\r\nfine-tune", body);
        Assert.DoesNotContain("assistants", body);
        Assert.Contains("name=\"expires_after[anchor]\"\r\n\r\ncreated_at", body);
        Assert.Contains("name=\"expires_after[seconds]\"\r\n\r\n3600", body);
        Assert.Contains("name=\"tags[1]\"\r\n\r\ntwo", body);
        Assert.Contains("name=enabled\r\n\r\ntrue", body);
        Assert.Contains("name=weight\r\n\r\n1.5", body);
        Assert.Contains("name=optional\r\n\r\n\r\n", body);
        Assert.Contains("filename=notes.txt", body);
        Assert.Contains("\r\n\r\nhello\r\n", body);

        await ai.Generate(new UploadAiFile([1], "notes.txt", "fine-tune"));
        Assert.Contains("name=purpose\r\n\r\nfine-tune", http.Requests[1].Body);
        await ai.Generate(new UploadAiFile([1], "notes.txt"));
        Assert.Contains("name=purpose\r\n\r\nassistants", http.Requests[2].Body);
    }

    [Theory]
    [InlineData("file")]
    [InlineData("File")]
    [InlineData("file[content]")]
    [InlineData("filename")]
    [InlineData("")]
    public async Task File_provider_options_cannot_replace_the_file(string key)
    {
        using var http = new HttpStub(_ => throw new InvalidOperationException("Must not send."));
        await Assert.ThrowsAsync<ArgumentException>(() => Manager(http).Generate(new UploadAiFile([1], "notes.txt")
        {
            ProviderOptions = new Dictionary<string, object?> { [key] = "replacement" },
        }));
        Assert.Empty(http.Requests);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Empty_structured_file_options_are_rejected_instead_of_dropped(bool array)
    {
        using var http = new HttpStub(_ => throw new InvalidOperationException("Must not send."));
        await Assert.ThrowsAsync<ArgumentException>(() => Manager(http).Generate(new UploadAiFile([1], "notes.txt")
        {
            ProviderOptions = new Dictionary<string, object?> { ["empty"] = array ? Array.Empty<string>() : new Dictionary<string, object?>() },
        }));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Gemini_rejects_file_provider_options_before_sending()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ai:default"] = "google", ["ai:providers:google:driver"] = "gemini", ["ai:providers:google:key"] = "secret",
        }).Build();
        using var http = new HttpStub(_ => throw new InvalidOperationException("Must not send."));
        using var services = new ServiceCollection().BuildServiceProvider();
        await Assert.ThrowsAsync<NotSupportedException>(() => new AiManager(config, http, services).Generate(new UploadAiFile([1], "notes.txt")
        {
            ProviderOptions = new Dictionary<string, object?> { ["purpose"] = "fine-tune" },
        }));
        Assert.Empty(http.Requests);
    }

    [Fact]
    public async Task Embedding_cache_keys_include_input_model_dimensions_and_never_charge_cached_usage()
    {
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(new ConfigurationBuilder().Build())
            .AddSingleton<CacheManager>().BuildServiceProvider();
        using var http = new HttpStub(_ => Json("""{"data":[{"index":0,"embedding":[0.1,0.2]}],"usage":{"total_tokens":2}}"""));
        var ai = Manager(http, services);
        var request = new GenerateEmbeddings(["one"], 2) { CacheDuration = TimeSpan.FromMinutes(5) };
        var first = await ai.Generate(request);
        var cached = await ai.Generate(request);
        Assert.False(first.Cached);
        Assert.True(cached.Cached);
        Assert.Null(cached.Usage);
        Assert.Equal(first.Value[0], cached.Value[0]);
        await ai.Generate(request with { Inputs = ["two"] });
        await ai.Generate(request, new(Model: "other-model"));
        await ai.Generate(request with { Dimensions = null });
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task Gemini_native_media_and_multimodal_embeddings_preserve_formats_and_input_groups()
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ai:default"] = "google", ["ai:providers:google:driver"] = "gemini",
            ["ai:providers:google:key"] = "secret", ["ai:providers:google:headers:X-Tenant"] = "a",
        }).Build();
        using var http = new HttpStub(r =>
        {
            Assert.Equal("secret", r.Headers["x-goog-api-key"]);
            Assert.Equal("a", r.Headers["X-Tenant"]);
            Assert.Null(r.Authorization);
            if (r.Uri.AbsolutePath.EndsWith(":batchEmbedContents"))
                return Json("""{"embeddings":[{"values":[0.1,0.2]},{"values":[0.3,0.4]}]}""");
            if (r.Uri.AbsolutePath.Contains("image"))
                return Json("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"inlineData":{"mimeType":"image/png","data":"AQI="}}]}}]}""");
            if (r.Uri.AbsolutePath.Contains("tts"))
                return Json("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"inlineData":{"mimeType":"audio/L16;codec=pcm;rate=24000","data":"AQIDBA=="}}]}}]}""");
            return Json("""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"text":"spoken words"}]}}]}""");
        });
        using var services = new ServiceCollection().AddSingleton<IConfiguration>(config).AddSingleton<CacheManager>().BuildServiceProvider();
        var ai = new AiManager(config, http, services);
        var image = new DataContent(new byte[] { 1, 2 }, "image/png");
        Assert.Equal(new byte[] { 1, 2 }, (await ai.Generate(new GenerateImages("edit") { Attachments = [image] })).Value[0].Data);
        var audio = (await ai.Generate(new GenerateSpeech("hi", Voice: "Kore", Format: "wav"))).Value;
        Assert.Equal("RIFF", Encoding.ASCII.GetString(audio, 0, 4));
        Assert.Equal(24000, BitConverter.ToInt32(audio, 24));
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, audio[44..]);
        Assert.Equal("spoken words", (await ai.Generate(new TranscribeAudio([1, 2], "audio.wav"))).Value);
        var request = new GenerateEmbeddings([], 2)
        {
            ContentInputs = [[new TextContent("cat"), image], [new TextContent("dog")]], CacheDuration = TimeSpan.FromMinutes(1),
        };
        var vectors = await ai.Generate(request);
        Assert.True((await ai.Generate(request)).Cached);
        Assert.Equal(.3f, vectors.Value[1][0]);
        using var body = JsonDocument.Parse(http.Requests[3].Body);
        Assert.Equal(2, body.RootElement.GetProperty("requests").GetArrayLength());
        Assert.Equal(2, body.RootElement.GetProperty("requests")[0].GetProperty("content").GetProperty("parts").GetArrayLength());
        Assert.Equal(2, body.RootElement.GetProperty("requests")[0].GetProperty("outputDimensionality").GetInt32());
        await Assert.ThrowsAsync<NotSupportedException>(() => ai.Generate(new GenerateSpeech("bad mp3")));
        Assert.Equal(4, http.Requests.Count);
    }

    [Fact]
    public async Task Gemini_speech_accepts_WAV_from_newer_TTS_models()
    {
        // RIFF/WAVE with 16-bit mono PCM, followed by a provenance chunk like Gemini's C2PA block.
        static byte[] Wave()
        {
            using var stream = new MemoryStream();
            using var w = new BinaryWriter(stream);
            w.Write("RIFF"u8); w.Write(0); w.Write("WAVE"u8);
            w.Write("fmt "u8); w.Write(16); w.Write((short)1); w.Write((short)1); w.Write(24000); w.Write(48000); w.Write((short)2); w.Write((short)16);
            w.Write("data"u8); w.Write(4); w.Write(new byte[] { 1, 2, 3, 4 });
            w.Write("C2PA"u8); w.Write(3); w.Write(new byte[] { 9, 9, 9, 0 });
            return stream.ToArray();
        }
        var wave = Wave();
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["ai:default"] = "google", ["ai:providers:google:driver"] = "gemini", ["ai:providers:google:key"] = "secret",
        }).Build();
        var mime = "audio/wav";
        using var http = new HttpStub(_ => Json($$$"""{"candidates":[{"finishReason":"STOP","content":{"parts":[{"inlineData":{"mimeType":"{{{mime}}}","data":"{{{Convert.ToBase64String(wave)}}}"}}]}}]}"""));
        var ai = new AiManager(config, http, new ServiceCollection().BuildServiceProvider());
        Assert.Equal(wave, (await ai.Generate(new GenerateSpeech("hi", Voice: "Kore", Format: "wav"))).Value);
        Assert.Equal(new byte[] { 1, 2, 3, 4 }, (await ai.Generate(new GenerateSpeech("hi", Voice: "Kore", Format: "pcm"))).Value);
        wave = [.. "RIFF"u8, 0, 0, 0, 0, .. "WAVE"u8];
        await Assert.ThrowsAsync<JsonException>(() => ai.Generate(new GenerateSpeech("hi", Voice: "Kore", Format: "wav")));
        mime = "audio/mpeg";
        await Assert.ThrowsAsync<NotSupportedException>(() => ai.Generate(new GenerateSpeech("hi", Voice: "Kore", Format: "wav")));
    }
}
