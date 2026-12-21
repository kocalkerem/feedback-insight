using FeedbackInsight.Classifier.Worker;
using FeedbackInsight.Data;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.AddAzureServiceBusClient("messaging");
builder.AddSqlServerDbContext<FeedbackDbContext>("feedbackdb");

builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<IFeedbackClassifier, FakeFeedbackClassifier>();
builder.Services.AddSingleton<FeedbackMessageHandler>();
builder.Services.AddHostedService<Worker>();

builder.Build().Run();
