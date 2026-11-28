using System.Text.Json;

namespace DotBlaze.ArtificialIntelligence;

internal static class MistralTranscription
{
    internal static HttpRequestMessage Request(AiRequest request, string? model)
    {
        var (data, filename, language) = request switch
        {
            TranscribeAudio audio => (audio.Data, audio.Filename, audio.Language),
            TranscribeSpeakers speakers => (speakers.Data, speakers.Filename, speakers.Language),
            _ => throw new NotSupportedException($"Mistral transcription does not support {request.GetType().Name}."),
        };
        if (language is not null && (language.Length != 2 || !language.All(char.IsAsciiLetter)))
            throw new ArgumentException("Mistral transcription language must be a two-letter ISO 639-1 code.");
        var content = new MultipartFormDataContent
        {
            { new ByteArrayContent(data), "file", Path.GetFileName(filename) },
            { new StringContent(model!), "model" },
        };
        if (language is not null) content.Add(new StringContent(language), "language");
        if (request is TranscribeSpeakers)
        {
            content.Add(new StringContent("true"), "diarize");
            content.Add(new StringContent("segment"), "timestamp_granularities");
        }
        return new(HttpMethod.Post, "audio/transcriptions") { Content = content };
    }

    internal static object Parse(AiRequest request, JsonElement root)
    {
        var text = root.GetProperty("text").GetString() ?? throw new JsonException("Missing transcription text.");
        if (request is TranscribeAudio) return text;
        var segments = new List<TranscriptSegment>();
        foreach (var segment in root.GetProperty("segments").EnumerateArray())
        {
            var speaker = segment.GetProperty("speaker_id").GetString();
            var value = segment.GetProperty("text").GetString();
            if (string.IsNullOrWhiteSpace(speaker) || value is null
                || !segment.TryGetProperty("start", out var startValue) || startValue.ValueKind != JsonValueKind.Number || !startValue.TryGetDouble(out var start)
                || !segment.TryGetProperty("end", out var endValue) || endValue.ValueKind != JsonValueKind.Number || !endValue.TryGetDouble(out var end)
                || !double.IsFinite(start) || !double.IsFinite(end) || start < 0 || end < start)
                throw new JsonException("Invalid diarized transcript segment: speaker and timestamps are required.");
            segments.Add(new(speaker, value, start, end));
        }
        return new DiarizedTranscript(text, segments);
    }
}
