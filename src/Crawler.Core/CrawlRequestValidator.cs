using Crawler.Core.Options;

namespace Crawler.Core;

public static class CrawlRequestValidator
{
    /// <returns>The parsed URL and the depth to use.</returns>
    /// <exception cref="InvalidCrawlRequestException">The request is not valid.</exception>
    public static (Uri Url, int MaxDepth) Validate(string? url, int? maxDepth, CrawlerOptions options)
    {
        if (string.IsNullOrWhiteSpace(url))
        {
            throw new InvalidCrawlRequestException("url is required.");
        }

        if (url.Trim().Length > options.MaxUrlLength)
        {
            throw new InvalidCrawlRequestException($"url must not be longer than {options.MaxUrlLength} characters.");
        }

        var parsedUrl = UrlNormalizer.Normalize(url)
            ?? throw new InvalidCrawlRequestException("url must be an absolute http or https URL.");

        // Non-ASCII characters grow when they are percent-encoded, and the database stores the normalized URL.
        if (parsedUrl.AbsoluteUri.Length > options.MaxUrlLength)
        {
            throw new InvalidCrawlRequestException(
                $"url must not be longer than {options.MaxUrlLength} characters after normalization.");
        }

        if (InternalNetwork.IsInternalHost(parsedUrl))
        {
            throw new InvalidCrawlRequestException("url must not point to localhost or a private network.");
        }

        var depth = maxDepth ?? options.DefaultMaxDepth;
        if (depth < 0 || depth > options.MaxAllowedDepth)
        {
            throw new InvalidCrawlRequestException($"maxDepth must be between 0 and {options.MaxAllowedDepth}.");
        }

        return (parsedUrl, depth);
    }
}
