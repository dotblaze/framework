using System.Text.Json.Nodes;
using Microsoft.Extensions.AI;

namespace DotBlaze.ArtificialIntelligence;

internal static class ProviderReasoning
{
    static void Validate(ReasoningOptions reasoning)
    {
        if (reasoning.Effort is { } effort && !Enum.IsDefined(effort)
            || reasoning.Output is { } output && !Enum.IsDefined(output))
            throw new ArgumentException("Invalid reasoning configuration.");
    }

    internal static void Anthropic(JsonObject body, ChatOptions options)
    {
        if (options.Reasoning is not { } reasoning) return;
        Validate(reasoning);
        var model = options.ModelId!;
        if (reasoning.Effort == ReasoningEffort.None)
        {
            if (model.StartsWith("claude-fable-", StringComparison.Ordinal) || model.StartsWith("claude-mythos-", StringComparison.Ordinal)
                || model.StartsWith("claude-opus-5-5", StringComparison.Ordinal) || model.StartsWith("claude-sonnet-5-5", StringComparison.Ordinal))
                throw new NotSupportedException($"Thinking cannot be disabled on {model}.");
            if (reasoning.Output is ReasoningOutput.Summary or ReasoningOutput.Full)
                throw new ArgumentException("Disabled thinking cannot return reasoning output.");
            body["thinking"] = new JsonObject { ["type"] = "disabled" };
            return;
        }
        if (options.ToolMode is RequiredChatToolMode)
            throw new NotSupportedException("Anthropic thinking does not support forced tool choice.");
        if (options.Temperature is { } temperature && temperature != 1 || options.TopK is not null || options.TopP is < .95f)
            throw new NotSupportedException("Anthropic thinking requires temperature 1, no top_k, and top_p >= 0.95.");
        var legacy = model.StartsWith("claude-3-7-", StringComparison.Ordinal)
            || new[] { "claude-sonnet-4", "claude-opus-4", "claude-haiku-4" }.Any(prefix =>
                model == prefix || model.StartsWith(prefix + "-0", StringComparison.Ordinal) || model.StartsWith(prefix + "-1", StringComparison.Ordinal)
                || model.StartsWith(prefix + "-5", StringComparison.Ordinal) || model.StartsWith(prefix + "-202", StringComparison.Ordinal));
        var thinking = new JsonObject { ["type"] = legacy ? "enabled" : "adaptive" };
        if (legacy)
        {
            var budget = reasoning.Effort switch
            {
                ReasoningEffort.Low => 1024, ReasoningEffort.High => 16384,
                ReasoningEffort.ExtraHigh => 32768, _ => 8192,
            };
            if (options.MaxOutputTokens is { } max && max <= budget)
                throw new ArgumentException($"Anthropic max output tokens must exceed the thinking budget ({budget}).");
            thinking["budget_tokens"] = budget;
            body["max_tokens"] = options.MaxOutputTokens ?? budget + 4096;
        }
        else if (reasoning.Effort is { } level)
        {
            var config = body["output_config"] as JsonObject ?? new JsonObject();
            config["effort"] = level == ReasoningEffort.ExtraHigh
                ? model.StartsWith("claude-opus-4-6", StringComparison.Ordinal)
                    || model.StartsWith("claude-sonnet-4-6", StringComparison.Ordinal)
                    || model.StartsWith("claude-mythos-preview", StringComparison.Ordinal) ? "max" : "xhigh"
                : level.ToString().ToLowerInvariant();
            if (body["output_config"] is null) body["output_config"] = config;
        }
        if (reasoning.Output is { } display)
            thinking["display"] = display == ReasoningOutput.None ? "omitted" : "summarized";
        body["thinking"] = thinking;
    }

    internal static JsonObject Gemini(ReasoningOptions reasoning, string model)
    {
        Validate(reasoning);
        if (model.StartsWith("models/", StringComparison.Ordinal)) model = model["models/".Length..];
        var config = new JsonObject();
        if (reasoning.Output is { } display) config["includeThoughts"] = display != ReasoningOutput.None;
        if (reasoning.Effort is not { } level) return config;
        if (model.StartsWith("gemini-2.5-", StringComparison.Ordinal))
        {
            var pro = model.StartsWith("gemini-2.5-pro", StringComparison.Ordinal);
            if (pro && level == ReasoningEffort.None)
                throw new NotSupportedException("Gemini 2.5 Pro cannot disable thinking.");
            config["thinkingBudget"] = level switch
            {
                ReasoningEffort.None => 0, ReasoningEffort.Low => 1024,
                ReasoningEffort.Medium => 8192, ReasoningEffort.High => 16384,
                _ => pro ? 32768 : 24576,
            };
        }
        else if (model.StartsWith("gemini-3", StringComparison.Ordinal))
        {
            if (level == ReasoningEffort.None)
                throw new NotSupportedException("Gemini 3 cannot disable thinking; use low effort instead.");
            // Gemini 3 Pro only offers low/high; map medium upward rather than disabling reasoning.
            config["thinkingLevel"] = level switch
            {
                ReasoningEffort.Low => "LOW",
                ReasoningEffort.Medium when !model.StartsWith("gemini-3-pro", StringComparison.Ordinal) => "MEDIUM",
                _ => "HIGH",
            };
        }
        else throw new NotSupportedException($"Reasoning effort mapping is not defined for Gemini model '{model}'.");
        return config;
    }
}
