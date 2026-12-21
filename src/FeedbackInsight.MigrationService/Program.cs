using FeedbackInsight.Data;
using FeedbackInsight.MigrationService;

var builder = Host.CreateApplicationBuilder(args);
builder.AddServiceDefaults();
builder.AddSqlServerDbContext<FeedbackDbContext>("feedbackdb");
builder.Services.AddHostedService<MigrationRunner>();

builder.Build().Run();
