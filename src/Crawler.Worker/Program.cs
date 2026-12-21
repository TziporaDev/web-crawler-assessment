var builder = WebApplication.CreateBuilder(args);

// The worker is a web host only so that it can expose /health.
builder.Services.AddHealthChecks();

var app = builder.Build();

app.MapHealthChecks("/health");

app.Run();
