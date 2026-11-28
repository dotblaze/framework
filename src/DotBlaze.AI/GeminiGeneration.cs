using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

internal static class GeminiGeneration
{
    internal static HttpRequestMessage Request(AiRequest request, string model)
    {
        model = model.StartsWith("models/", StringComparison.Ordinal) ? model[7..] : model;
        if (string.IsNullOrWhiteSpace(model) || model.Contains('/') || model is "." or "..")
            throw new ArgumentException("Specify a Gemini model ID.");
        var path = "models/" + Uri.EscapeDataString(model);
        if (request is GenerateEmbeddings embeddings)
        {
            var inputs = embeddings.ContentInputs ?? embeddings.Inputs.Select(text => (IReadOnlyList<AIContent>)[new TextContent(text)]).ToArray();
            return Post(path + ":batchEmbedContents", new
            {
                requests = inputs.Select(parts => new
                {
                    model = "models/" + model, content = new { parts = parts.Select(Part).ToArray() },
                    outputDimensionality = embeddings.Dimensions,
                }),
            });
        }
        var parts = new JsonArray();
        var generation = new JsonObject();
        switch (request)
        {
            case GenerateImages image:
                if (image.Count != 1 || image.Quality is not (null or "auto"))
                    throw new NotSupportedException("Gemini images support one image request and automatic quality.");
                parts.Add(new JsonObject { ["text"] = image.Prompt });
                foreach (var attachment in image.Attachments) parts.Add(Part(attachment));
                generation["responseModalities"] = new JsonArray("TEXT", "IMAGE");
                generation["imageConfig"] = new JsonObject { ["aspectRatio"] = image.Size switch
                {
                    "1024x1024" => "1:1", "1024x1536" => "2:3", "1536x1024" => "3:2",
                    _ => throw new NotSupportedException("Use Square, Portrait, or Landscape with Gemini images."),
                } };
                break;
            case GenerateSpeech speech:
                if (speech.Format is not ("wav" or "pcm"))
                    throw new NotSupportedException("Gemini speech supports wav or pcm. Set Format explicitly.");
                parts.Add(new JsonObject { ["text"] = string.IsNullOrEmpty(speech.Instructions) ? speech.Text : speech.Instructions + "\n\n" + speech.Text });
                generation["responseModalities"] = new JsonArray("AUDIO");
                generation["speechConfig"] = new JsonObject
                {
                    ["voiceConfig"] = new JsonObject { ["prebuiltVoiceConfig"] = new JsonObject { ["voiceName"] = speech.Voice == "alloy" ? "Kore" : speech.Voice } },
                };
                break;
            case TranscribeAudio audio:
                parts.Add(new JsonObject { ["text"] = "Transcribe this audio verbatim. Return only the transcript."
                    + (audio.Language is null ? "" : " The language is " + audio.Language + ".") });
                parts.Add(Part(new DataContent(audio.Data, AudioType(audio.Filename))));
                break;
            default:
                throw new NotSupportedException($"Gemini generation does not support {request.GetType().Name}.");
        }
        return Post(path + ":generateContent", new JsonObject
        {
            ["contents"] = new JsonArray(new JsonObject { ["role"] = "user", ["parts"] = parts }),
            ["generationConfig"] = generation,
        });
    }

    internal static JsonObject Part(AIContent content) => content switch
    {
        TextContent text => new() { ["text"] = text.Text },
        DataContent data => new() { ["inlineData"] = new JsonObject { ["mimeType"] = data.MediaType, ["data"] = Convert.ToBase64String(data.Data.Span) } },
        UriContent uri => new() { ["fileData"] = new JsonObject { ["mimeType"] = uri.MediaType, ["fileUri"] = uri.Uri.ToString() } },
        _ => throw new NotSupportedException($"Unsupported Gemini media input: {content.GetType().Name}."),
    };

    static HttpRequestMessage Post(string path, object body) => new(HttpMethod.Post, path)
    {
        Content = JsonContent.Create(body, options: new JsonSerializerOptions(Agent.Json)
        {
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
        }),
    };

    internal static object Parse(AiRequest request, JsonElement root)
    {
        if (request is GenerateEmbeddings embeddings)
        {
            var vectors = root.GetProperty("embeddings").EnumerateArray()
                .Select(item => item.GetProperty("values").EnumerateArray().Select(value => value.GetSingle()).ToArray()).ToArray();
            if (vectors.Length != embeddings.InputCount || vectors.Any(v => v.Length == 0 || v.Any(n => !float.IsFinite(n))
                || v.Length != (embeddings.Dimensions ?? vectors[0].Length)))
                throw new JsonException("Invalid Gemini embedding count, dimensions, or values.");
            return vectors;
        }
        if (root.TryGetProperty("promptFeedback", out var feedback) && feedback.TryGetProperty("blockReason", out var blocked))
            throw new InvalidOperationException("Gemini blocked generation: " + blocked.GetString());
        var candidates = root.GetProperty("candidates");
        var finish = candidates.GetArrayLength() == 0 ? null
            : candidates[0].TryGetProperty("finishReason", out var reason) ? reason.GetString() : null;
        if (finish != "STOP")
            throw new InvalidDataException($"Gemini media generation did not complete (finishReason: {finish ?? "none"}).");
        var parts = candidates[0].GetProperty("content").GetProperty("parts").EnumerateArray().ToArray();
        if (request is TranscribeAudio)
            return string.Concat(parts.Where(p => p.TryGetProperty("text", out _) && !(p.TryGetProperty("thought", out var thought) && thought.GetBoolean()))
                .Select(p => p.GetProperty("text").GetString()));
        var data = parts.Where(p => p.TryGetProperty("inlineData", out _)).Select(p => p.GetProperty("inlineData")).ToArray();
        if (request is GenerateImages)
        {
            var images = data.Where(p => p.GetProperty("mimeType").GetString()!.StartsWith("image/", StringComparison.Ordinal))
                .Select(p => new GeneratedImage(Convert.FromBase64String(p.GetProperty("data").GetString()!)) { MediaType = p.GetProperty("mimeType").GetString()! }).ToArray();
            if (images.Length == 0 || images.Any(i => i.Data!.Length == 0)) throw new JsonException("Gemini returned no image.");
            return images;
        }
        if (request is GenerateSpeech speech)
        {
            if (data.Length != 1) throw new JsonException("Gemini returned no single audio output.");
            var mime = data[0].GetProperty("mimeType").GetString()!;
            var bytes = Convert.FromBase64String(data[0].GetProperty("data").GetString()!);
            // Newer TTS models return a complete WAV file (with a C2PA provenance chunk) instead of raw PCM.
            if (mime.StartsWith("audio/wav", StringComparison.OrdinalIgnoreCase) || mime.StartsWith("audio/x-wav", StringComparison.OrdinalIgnoreCase))
                return speech.Format == "wav" ? ValidWave(bytes) : WavePcm(bytes);
            if (!mime.StartsWith("audio/L16", StringComparison.OrdinalIgnoreCase))
                throw new NotSupportedException($"Expected Gemini PCM or WAV audio, got '{mime}'.");
            if (bytes.Length == 0 || bytes.Length % 2 != 0) throw new JsonException("Invalid PCM audio.");
            var rate = mime.Split(';').Select(p => p.Trim()).FirstOrDefault(p => p.StartsWith("rate=", StringComparison.OrdinalIgnoreCase));
            var sampleRate = rate is null ? 24000 : int.Parse(rate[5..], System.Globalization.CultureInfo.InvariantCulture);
            if (sampleRate is < 8000 or > 192000) throw new JsonException("Invalid audio sample rate.");
            return speech.Format == "pcm" ? bytes : Wave(bytes, sampleRate);
        }
        throw new NotSupportedException();
    }

    static byte[] ValidWave(byte[] wave)
    {
        _ = WavePcm(wave);
        return wave;
    }

    /// <summary>The 16-bit PCM samples of a RIFF/WAVE file.</summary>
    static byte[] WavePcm(byte[] wave)
    {
        if (wave.Length < 12 || !wave.AsSpan(0, 4).SequenceEqual("RIFF"u8) || !wave.AsSpan(8, 4).SequenceEqual("WAVE"u8))
            throw new JsonException("Invalid WAV audio.");
        var format = false;
        for (var offset = 12; offset + 8 <= wave.Length;)
        {
            var id = wave.AsSpan(offset, 4);
            var size = BitConverter.ToInt32(wave, offset + 4);
            if (size < 0 || offset + 8 + (long)size > wave.Length) throw new JsonException("Invalid WAV chunk.");
            if (id.SequenceEqual("fmt "u8))
            {
                if (size < 16 || BitConverter.ToInt16(wave, offset + 8) != 1 || BitConverter.ToInt16(wave, offset + 22) != 16)
                    throw new NotSupportedException("Expected 16-bit PCM WAV audio.");
                format = true;
            }
            else if (id.SequenceEqual("data"u8))
            {
                if (!format || size == 0 || size % 2 != 0) throw new JsonException("Invalid WAV audio data.");
                return wave.AsSpan(offset + 8, size).ToArray();
            }
            offset += 8 + size + (size & 1);
        }
        throw new JsonException("WAV audio has no data.");
    }

    static byte[] Wave(byte[] pcm, int sampleRate)
    {
        using var output = new MemoryStream();
        using var writer = new BinaryWriter(output, Encoding.ASCII);
        writer.Write("RIFF"u8); writer.Write(checked(pcm.Length + 36)); writer.Write("WAVEfmt "u8);
        writer.Write(16); writer.Write((short)1); writer.Write((short)1); writer.Write(sampleRate);
        writer.Write(sampleRate * 2); writer.Write((short)2); writer.Write((short)16);
        writer.Write("data"u8); writer.Write(pcm.Length); writer.Write(pcm);
        return output.ToArray();
    }

    static string AudioType(string filename) => Path.GetExtension(filename).ToLowerInvariant() switch
    {
        ".mp3" => "audio/mpeg", ".wav" => "audio/wav", ".flac" => "audio/flac", ".ogg" or ".opus" => "audio/ogg",
        ".m4a" or ".mp4" => "audio/mp4", ".aac" => "audio/aac",
        _ => throw new ArgumentException("Use a supported audio filename extension."),
    };

    internal static UsageDetails? Usage(JsonElement root)
    {
        if (!root.TryGetProperty("usageMetadata", out var usage)) return null;
        long? Count(string name) => usage.TryGetProperty(name, out var value) ? value.GetInt64() : null;
        return new() { InputTokenCount = Count("promptTokenCount"), OutputTokenCount = Count("candidatesTokenCount"), TotalTokenCount = Count("totalTokenCount") };
    }
}
