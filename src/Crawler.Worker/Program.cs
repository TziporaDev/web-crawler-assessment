using Crawler.Infrastructure.Messaging;
using Crawler.Infrastructure.Persistence;

// The worker is a web host only so that it can expose /health.
var builder = WebApplication.CreateBuilder(args);

// The API applies the migrations; the worker starts after it (see docker-compose.yml).
builder.Services.AddCrawlerDatabase(builder.Configuration);
builder.Services.AddCrawlerKafka();

var app = builder.Build();

app.MapHealthChecks("/health");

app.Run();
