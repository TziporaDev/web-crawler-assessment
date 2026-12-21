using Crawler.Core;
using Crawler.Infrastructure;
using Crawler.Infrastructure.Http;
using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Persistence;
using Crawler.Worker.Crawling;
using Crawler.Worker.Messaging;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using OpenTelemetry.Metrics;

// The worker is a web host only so that it can expose /health and /metrics.
var builder = WebApplication.CreateBuilder(args);

// The API applies the migrations; the worker starts after it (see docker-compose.yml).
builder.Services.AddCrawlerDatabase(builder.Configuration);
builder.Services.AddCrawlerKafka(statusWhenDown: HealthStatus.Unhealthy);
builder.Services.AddCrawlerOptions();
builder.Services.AddPageFetcher();
builder.Services.AddScoped<CrawlEngine>();
builder.Services.AddSingleton<KafkaTopicCreator>();
builder.Services.AddSingleton<CrawlJobHandler>();
builder.Services.AddHostedService<CrawlJobConsumer>();
builder.Services.AddOpenTelemetry()
    .WithMetrics(metrics => metrics.AddMeter(CrawlerMetrics.MeterName).AddPrometheusExporter());

var app = builder.Build();

app.MapHealthChecks("/health");
app.MapPrometheusScrapingEndpoint(); // /metrics

app.Run();
