using System.Net;
using Crawler.Core;
using Crawler.Core.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Http;

public static class PageFetcherExtensions
{
    public static IServiceCollection AddPageFetcher(this IServiceCollection services)
    {
        services.AddHttpClient<IPageFetcher, HttpPageFetcher>((provider, http) =>
            {
                http.Timeout = Timeout.InfiniteTimeSpan; // HttpPageFetcher has its own, configurable one
                http.DefaultRequestHeaders.UserAgent.ParseAdd(
                    provider.GetRequiredService<IOptions<CrawlerOptions>>().Value.UserAgent);
            })
            .ConfigurePrimaryHttpMessageHandler(CreateHandler);
        return services;
    }

    public static SocketsHttpHandler CreateHandler() => new()
    {
        ConnectCallback = PublicAddressConnector.ConnectAsync,
        AllowAutoRedirect = false, // HttpPageFetcher checks every redirect
        UseProxy = false,          // with a proxy, ConnectCallback would check the proxy's IP, not the site's
        UseCookies = false,
        AutomaticDecompression = DecompressionMethods.All
    };
}
