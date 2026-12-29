using FeedbackInsight.Ingest.Api;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddFeedbackQueue();
builder.Services.AddSingleton(TimeProvider.System);

var app = builder.Build();
app.MapDefaultEndpoints();

app.MapGet("/", () => "FeedbackInsight.Ingest.Api");
app.MapFeedbackEndpoints();

app.Run();
