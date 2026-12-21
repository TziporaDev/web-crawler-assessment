using Crawler.Core;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Crawler.Infrastructure.Persistence;

public static class DatabaseExtensions
{
    /// <summary>Registers the DbContext and its health check. Used by the API and the worker.</summary>
    public static IServiceCollection AddCrawlerDatabase(this IServiceCollection services, IConfiguration configuration)
    {
        var connectionString = configuration.GetConnectionString("Crawler");
        if (string.IsNullOrWhiteSpace(connectionString))
        {
            throw new InvalidOperationException("ConnectionStrings__Crawler is not configured.");
        }

        services.TryAddSingleton(TimeProvider.System);
        services.AddSingleton<AuditInterceptor>();
        services.AddDbContext<CrawlerDbContext>((provider, options) => options
            .UseSqlServer(connectionString, sql => sql.EnableRetryOnFailure()) // deadlocks, timeouts
            .AddInterceptors(provider.GetRequiredService<AuditInterceptor>()));

        services.AddScoped<IJobRepository, JobRepository>();
        services.AddScoped<IPageRepository, PageRepository>();
        services.AddScoped<IOutboxRepository, OutboxRepository>();
        services.AddHealthChecks().AddDbContextCheck<CrawlerDbContext>("sqlserver");
        return services;
    }

    /// <summary>Creates the database if needed and applies new migrations. Called by the API only.</summary>
    public static async Task MigrateDatabaseAsync(this IServiceProvider services)
    {
        await using var scope = services.CreateAsyncScope();
        var database = scope.ServiceProvider.GetRequiredService<CrawlerDbContext>().Database;
        if (database.IsSqlServer())
        {
            await database.MigrateAsync();
        }
        else
        {
            // The migrations are written for SQL Server. The API tests run on SQLite and take the schema from the model.
            await database.EnsureCreatedAsync();
        }
    }
}
