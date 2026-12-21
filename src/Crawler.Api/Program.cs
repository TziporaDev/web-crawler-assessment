using Crawler.Infrastructure.Persistence;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddCrawlerDatabase(builder.Configuration);

var app = builder.Build();

// Before app.Run(), so /health answers only when the tables exist.
await app.Services.MigrateDatabaseAsync();

app.MapHealthChecks("/health");

app.Run();
