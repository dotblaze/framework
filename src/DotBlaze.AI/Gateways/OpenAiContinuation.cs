using System.Security.Cryptography;
using System.Text;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

internal static class OpenAiContinuation
{
    const string Prefix = "dotblaze-openai-poll-v1\n";

    internal static bool ValidId(string value, string prefix) => value.StartsWith(prefix, StringComparison.Ordinal)
        && value.Length > prefix.Length && value.Length <= 256
        && value.All(c => char.IsAsciiLetterOrDigit(c) || c is '_' or '-');

    internal static ResponseContinuationToken Create(string responseId, byte[] identity)
    {
        if (!ValidId(responseId, "resp_")) throw new InvalidDataException("OpenAI returned an invalid response ID.");
        var payload = Encoding.UTF8.GetBytes(Prefix + responseId);
        byte[] bytes = [.. payload, .. HMACSHA256.HashData(identity, payload)];
        return ResponseContinuationToken.FromBytes(bytes);
    }

    internal static string Read(ResponseContinuationToken token, byte[] identity)
    {
        var bytes = token.ToBytes().Span;
        if (bytes.Length <= 32 || bytes.Length > 512) throw Invalid();
        var payload = bytes[..^32];
        if (!CryptographicOperations.FixedTimeEquals(bytes[^32..], HMACSHA256.HashData(identity, payload))) throw Invalid();
        var text = Encoding.UTF8.GetString(payload);
        if (!text.StartsWith(Prefix, StringComparison.Ordinal) || !ValidId(text[Prefix.Length..], "resp_")) throw Invalid();
        return text[Prefix.Length..];
    }

    internal sealed record TextPart(string Id, int Index);

    internal sealed class StreamState
    {
        public string ResponseId { get; set; } = "";
        public string? ConversationId { get; set; }
        public string? Model { get; set; }
        public long Sequence { get; set; } = -1;
        public HashSet<string> Items { get; set; } = [];
        public List<TextPart> Text { get; set; } = [];
        public HashSet<string> Reasoning { get; set; } = [];
        public bool DeferItems { get; set; }
    }

    internal static ResponseContinuationToken CreateStream(StreamState state, byte[] identity)
    {
        var payload = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(state);
        if (payload.Length > 65536) throw new InvalidDataException("OpenAI stream checkpoint exceeds 64 KiB.");
        byte[] bytes = [.. payload, .. HMACSHA256.HashData(identity, payload)];
        return ResponseContinuationToken.FromBytes(bytes);
    }

    internal static StreamState ReadStream(ResponseContinuationToken token, byte[] identity)
    {
        var bytes = token.ToBytes().Span;
        if (bytes.Length <= 32 || bytes.Length > 65568) throw Invalid();
        var payload = bytes[..^32];
        if (!CryptographicOperations.FixedTimeEquals(bytes[^32..], HMACSHA256.HashData(identity, payload))) throw Invalid();
        try
        {
            var state = System.Text.Json.JsonSerializer.Deserialize<StreamState>(payload);
            if (state is null || !ValidId(state.ResponseId, "resp_") || state.Sequence < 0
                || state.Items is null || state.Text is null || state.Reasoning is null) throw Invalid();
            return state;
        }
        catch (System.Text.Json.JsonException) { throw Invalid(); }
    }

    static ArgumentException Invalid() => new("Invalid OpenAI polling token, or token belongs to a different provider, endpoint, or account.", "ContinuationToken");
}
