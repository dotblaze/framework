using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

/// <summary>Queue snapshot of JSON-compatible chat options. Executable tools belong in Agent.Tools().</summary>
public sealed class QueuedChatOptions
{
    public JsonElement Value { get; init; }

    internal static QueuedChatOptions? Capture(ChatOptions? options)
    {
        if (options is null) return null;
        Agent.ValidateLocalOptions(options);
        if (options.GetType() != typeof(ChatOptions) || options.RawRepresentationFactory is not null || options.Tools is { Count: > 0 }
            || options.ContinuationToken is not null)
            throw new NotSupportedException("Queued chat options cannot contain derived options, executable tools, raw factories, or continuation tokens. Declare tools in Agent.Tools().");
        try
        {
            var value = JsonSerializer.SerializeToElement(options, Json);
            var snapshot = new QueuedChatOptions { Value = value };
            _ = snapshot.Restore();
            return snapshot;
        }
        catch (Exception e) when (e is JsonException or NotSupportedException)
        {
            throw new NotSupportedException("Queued chat options must contain only JSON-compatible values.", e);
        }
    }

    internal ChatOptions Restore() => Value.Deserialize<ChatOptions>(Json)
        ?? throw new JsonException("Missing queued chat options.");

    static readonly JsonSerializerOptions Json = new(JsonSerializerDefaults.Web)
    {
        Converters = { new JsonValueConverter() },
    };

    // Keep primitive extension values as primitives: provider flags use bool/string type checks.
    sealed class JsonValueConverter : JsonConverter<object>
    {
        public override object? Read(ref Utf8JsonReader reader, Type type, JsonSerializerOptions options)
        {
            using var document = JsonDocument.ParseValue(ref reader);
            return FromJson(document.RootElement);
        }

        static object? FromJson(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.Null => null,
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.TryGetInt64(out var number) ? (object)number : value.GetDouble(),
            _ => value.Clone(),
        };

        public override void Write(Utf8JsonWriter writer, object value, JsonSerializerOptions options)
        {
            if (value is not (string or bool or byte or sbyte or short or ushort or int or uint or long or ulong or float or double or decimal
                or JsonElement or System.Text.Json.Nodes.JsonNode or System.Collections.IDictionary or System.Collections.IList))
                throw new NotSupportedException($"Option value {value.GetType().Name} is not a JSON value.");
            JsonSerializer.Serialize(writer, value, value.GetType(), options);
        }
    }
}
