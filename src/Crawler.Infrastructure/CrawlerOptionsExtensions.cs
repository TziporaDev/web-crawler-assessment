using Crawler.Core.Options;
using Microsoft.Extensions.DependencyInjection;

namespace Crawler.Infrastructure;

public static class CrawlerOptionsExtensions
{
    /// <summary>Registers the crawl settings. Bad settings stop the application at startup.</summary>
    public static IServiceCollection AddCrawlerOptions(this IServiceCollection services)
    {
        services.AddOptions<CrawlerOptions>()
            .BindConfiguration(CrawlerOptions.Section)
            .ValidateDataAnnotations()
            .Validate(options => options.DefaultMaxDepth <= options.MaxAllowedDepth,
                "Crawler:DefaultMaxDepth must not be greater than Crawler:MaxAllowedDepth.")
            .Validate(options => options.LeaseRenewSeconds < options.LeaseSeconds,
                "Crawler:LeaseRenewSeconds must be less than Crawler:LeaseSeconds.")
            .ValidateOnStart();
        return services;
    }
}
