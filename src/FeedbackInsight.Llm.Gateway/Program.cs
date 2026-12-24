using Azure.Core;
using Azure.Identity;
using FeedbackInsight.Contracts;
using FeedbackInsight.Llm.Gateway;
using OpenTelemetry.Metrics;
using Yarp.ReverseProxy.Configuration;
using Yarp.ReverseProxy.Transforms;

var builder = WebApplication.CreateBuilder(args);
builder.AddServiceDefaults();
builder.AddRedisClient("redis");

var gatewaySection = builder.Configuration.GetSection(GatewayOptions.SectionName);
var gatewayOptions = gatewaySection.Get<GatewayOptions>() ?? new GatewayOptions();
var upstream = gatewayOptions.Upstream
    ?? throw new InvalidOperationException("Gateway:Upstream is not configured.");

builder.Services.Configure<GatewayOptions>(gatewaySection);
builder.Services.AddSingleton(TimeProvider.System);
builder.Services.AddSingleton<GatewayMetrics>();
// Visual Studio here is signed in to another tenant and comes before az login in the chain (same fix as insighthub).
builder.Services.AddSingleton<TokenCredential>(_ => new DefaultAzureCredential(
    new DefaultAzureCredentialOptions { ExcludeVisualStudioCredential = true }));
builder.Services.AddSingleton<UpstreamTokenProvider>();
builder.Services.ConfigureOpenTelemetryMeterProvider(metrics => metrics.AddMeter(GatewayMetrics.MeterName));

builder.Services.AddReverseProxy()
    .LoadFromMemory(
        [new RouteConfig { RouteId = "openai", ClusterId = "llm", Match = new RouteMatch { Path = "/openai/{**rest}" } }],
        [new ClusterConfig
        {
            ClusterId = "llm",
            Destinations = new Dictionary<string, DestinationConfig> { ["upstream"] = new() { Address = upstream.ToString() } },
        }])
    .AddTransforms(context => context.AddRequestTransform(async transform =>
    {
        var headers = transform.ProxyRequest.Headers;
        // Callers hold no upstream credentials; whatever they send is dropped.
        headers.Remove("api-key");
        headers.Authorization = null;
        headers.Remove(LlmGatewayHeaders.ClientId);
        // Uncompressed upstream bodies, so cached bytes and usage parsing need no decoding.
        headers.AcceptEncoding.Clear();

        if (gatewayOptions.UseEntraAuth)
        {
            var tokens = transform.HttpContext.RequestServices.GetRequiredService<UpstreamTokenProvider>();
            var token = await tokens.GetTokenAsync(transform.HttpContext.RequestAborted);
            headers.Authorization = new("Bearer", token);
        }
    }));

var app = builder.Build();
app.MapDefaultEndpoints();

app.MapGet("/", () => "FeedbackInsight.Llm.Gateway");

// Runs only for proxied routes: limit first, so cache hits count against the client too.
app.MapReverseProxy(proxy =>
{
    proxy.UseMiddleware<RateLimitMiddleware>();
    proxy.UseMiddleware<ResponseCacheMiddleware>();
});

app.Run();
