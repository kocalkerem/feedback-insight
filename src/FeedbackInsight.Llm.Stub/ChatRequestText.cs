using System.Text.Json.Nodes;

namespace FeedbackInsight.Llm.Stub;

internal static class ChatRequestText
{
    // Content is either a string or an array of parts; only text parts count.
    public static string LastUserMessage(JsonNode? body)
    {
        var user = body?["messages"]?.AsArray()
            .LastOrDefault(m => m?["role"]?.GetValue<string>() == "user");

        return user?["content"] switch
        {
            JsonValue value => value.GetValue<string>(),
            JsonArray parts => string.Concat(parts
                .Where(p => p?["type"]?.GetValue<string>() == "text")
                .Select(p => p?["text"]?.GetValue<string>())),
            _ => string.Empty,
        };
    }
}
