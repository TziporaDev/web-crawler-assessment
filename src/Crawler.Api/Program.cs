using System.Text.Json.Serialization;
using Crawler.Api.Errors;
using Crawler.Api.Services;
using Crawler.Core;
using Crawler.Core.Options;
using Crawler.Infrastructure.Persistence;
using OpenTelemetry.Metrics;

var builder = WebApplication.CreateBuilder(args);

// Bad settings stop the application at startup.
builder.Services.AddOptions<CrawlerOptions>()
    .BindConfiguration(CrawlerOptions.Section)
    .ValidateDataAnnotations()
    .Validate(options => options.DefaultMaxDepth <= options.MaxAllowedDepth,
        "Crawler:DefaultMaxDepth must not be greater than Crawler:MaxAllowedDepth.")
    .ValidateOnStart();
builder.Services.AddOptions<KafkaOptions>()
    .BindConfiguration(KafkaOptions.Section)
    .ValidateDataAnnotations()
    .ValidateOnStart();

builder.Services.AddCrawlerDatabase(builder.Configuration);
builder.Services.AddScoped<JobService>();
builder.Services.AddErrorHandling();
builder.Services.AddControllers().AddJsonOptions(options =>
{
    options.JsonSerializerOptions.Converters.Add(new JsonStringEnumConverter()); // "Pending", not 0
    options.AllowInputFormatterExceptionMessages = false; // no .NET type names in 400 responses
});
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddMeter(CrawlerMetrics.MeterName).AddPrometheusExporter());

var app = builder.Build();

app.UseExceptionHandler();

// Before app.Run(), so /health answers only when the tables exist.
await app.Services.MigrateDatabaseAsync();

app.MapControllers();
app.MapHealthChecks("/health");
app.MapPrometheusScrapingEndpoint(); // /metrics

app.Run();
