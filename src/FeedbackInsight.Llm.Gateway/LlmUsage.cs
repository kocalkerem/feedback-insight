using System.Text.Json;

namespace FeedbackInsight.Llm.Gateway;

public sealed record LlmUsage(string Model, long PromptTokens, long CompletionTokens)
{
    // Reads the "usage" block of a chat completion; null when the body has none.
    public static LlmUsage? TryRead(ReadOnlySpan<byte> body)
    {
        try
        {
            using var document = JsonDocument.Parse(body.ToArray());
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !root.TryGetProperty("usage", out var usage)
                || usage.ValueKind != JsonValueKind.Object
                || !usage.TryGetProperty("prompt_tokens", out var prompt)
                || !usage.TryGetProperty("completion_tokens", out var completion)
                // TryGetInt64 throws instead of returning false on a non-number.
                || prompt.ValueKind != JsonValueKind.Number
                || completion.ValueKind != JsonValueKind.Number
                || !prompt.TryGetInt64(out var promptTokens)
                || !completion.TryGetInt64(out var completionTokens))
            {
                return null;
            }

            var model = root.TryGetProperty("model", out var m) && m.ValueKind == JsonValueKind.String
                ? m.GetString()!
                : "unknown";
            return new LlmUsage(model, promptTokens, completionTokens);
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
