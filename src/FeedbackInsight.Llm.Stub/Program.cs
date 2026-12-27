using System.Text.Json;
using System.Text.Json.Nodes;
using FeedbackInsight.Llm.Stub;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();

var app = builder.Build();
app.MapDefaultEndpoints();

// Tests switch the model "down" and "up" here.
var isDown = false;
app.MapPut("/outage/{enabled:bool}", (bool enabled) =>
{
    Volatile.Write(ref isDown, enabled);
    return Results.NoContent();
});

// Same path as the Azure OpenAI v1 API, so the gateway forwards to either without changes.
app.MapPost("/openai/v1/chat/completions", async (HttpRequest request, CancellationToken cancellationToken) =>
{
    if (Volatile.Read(ref isDown))
    {
        return Results.StatusCode(StatusCodes.Status503ServiceUnavailable);
    }

    var body = await JsonNode.ParseAsync(request.Body, cancellationToken: cancellationToken);
    var model = body?["model"]?.GetValue<string>() ?? "stub";
    var text = ChatRequestText.LastUserMessage(body);

    var (sentiment, category, urgency) = KeywordClassifier.Classify(text);
    var content = JsonSerializer.Serialize(new { sentiment, category, urgency });

    // Rough token counts so the gateway's token metric has numbers to record.
    var promptTokens = Math.Max(1, text.Length / 4);
    var completionTokens = Math.Max(1, content.Length / 4);

    return Results.Json(new
    {
        id = $"stub-{Guid.NewGuid():N}",
        @object = "chat.completion",
        created = DateTimeOffset.UtcNow.ToUnixTimeSeconds(),
        model,
        choices = new[]
        {
            new { index = 0, message = new { role = "assistant", content }, finish_reason = "stop" },
        },
        usage = new { prompt_tokens = promptTokens, completion_tokens = completionTokens, total_tokens = promptTokens + completionTokens },
    });
});

app.Run();
