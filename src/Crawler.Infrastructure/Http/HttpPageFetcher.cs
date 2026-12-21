using System.Diagnostics;
using System.Net;
using System.Text;
using Crawler.Core;
using Crawler.Core.Options;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Http;

public class HttpPageFetcher(HttpClient http, IOptions<CrawlerOptions> options, ILogger<HttpPageFetcher> logger)
    : IPageFetcher
{
    private static readonly string[] HtmlContentTypes = ["text/html", "application/xhtml+xml"];

    private readonly CrawlerOptions _options = options.Value;

    // Old encodings such as windows-1255 are not enabled in .NET by default.
    static HttpPageFetcher() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public async Task<FetchedPage> FetchAsync(Uri url, string? allowedHost, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await FetchOnceAsync(url, allowedHost, cancellationToken);
            }
            catch (PermanentFetchException exception)
            {
                LogFailure(url, exception.StatusCode, attempt, isTransient: false, exception.Message);
                throw;
            }
            catch (TransientFetchException exception)
            {
                LogFailure(url, exception.StatusCode, attempt, isTransient: true, exception.Message);
                if (attempt > _options.HttpRetryCount)
                {
                    throw;
                }
                CrawlerMetrics.FetchRetries.Add(1, new KeyValuePair<string, object?>(
                    "reason", exception.StatusCode?.ToString() ?? "network"));
            }

            await Task.Delay(_options.HttpRetryBaseDelayMs * (1 << (attempt - 1)), cancellationToken);
        }
    }

    private async Task<FetchedPage> FetchOnceAsync(Uri url, string? allowedHost, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(_options.HttpTimeoutSeconds));
        try
        {
            return await FollowRedirectsAsync(url, allowedHost, timeout.Token);
        }
        catch (HttpRequestException exception) when (exception.InnerException is PermanentFetchException blocked)
        {
            throw blocked; // from PublicAddressConnector
        }
        catch (OperationCanceledException exception) when (!cancellationToken.IsCancellationRequested)
        {
            throw new TransientFetchException(
                $"timed out after {_options.HttpTimeoutSeconds} seconds", innerException: exception);
        }
        catch (Exception exception) when (exception is HttpRequestException or IOException)
        {
            throw new TransientFetchException(
                $"could not be reached: {exception.Message}", innerException: exception);
        }
    }

    private async Task<FetchedPage> FollowRedirectsAsync(
        Uri url, string? allowedHost, CancellationToken cancellationToken)
    {
        var current = url;
        for (var redirects = 0; redirects <= _options.MaxRedirects; redirects++)
        {
            var started = Stopwatch.GetTimestamp();
            using var response = await http.GetAsync(
                current, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
            var statusCode = (int)response.StatusCode;
            try
            {
                if (statusCode is >= 300 and < 400 && response.Headers.Location is { } location)
                {
                    current = CheckRedirect(new Uri(current, location), allowedHost, statusCode);
                    continue;
                }

                CheckResponse(response, statusCode);
                var html = await ReadHtmlAsync(response, statusCode, cancellationToken);
                return new FetchedPage(current, statusCode, html);
            }
            finally
            {
                CrawlerMetrics.PageFetchDuration.Record(
                    Stopwatch.GetElapsedTime(started).TotalMilliseconds,
                    new KeyValuePair<string, object?>("statusCode", statusCode));
            }
        }

        throw new PermanentFetchException($"redirected more than {_options.MaxRedirects} times");
    }

    private static Uri CheckRedirect(Uri target, string? allowedHost, int statusCode)
    {
        if (target.Scheme != Uri.UriSchemeHttp && target.Scheme != Uri.UriSchemeHttps)
        {
            throw new PermanentFetchException($"redirected to an unsupported URL ({target.Scheme})", statusCode);
        }
        if (allowedHost is not null && !DomainLinkRatio.IsInternal(target, allowedHost))
        {
            throw new PermanentFetchException($"redirected to another host ({target.Host})", statusCode);
        }
        return target;
    }

    private static void CheckResponse(HttpResponseMessage response, int statusCode)
    {
        if (statusCode >= 500 || response.StatusCode == HttpStatusCode.TooManyRequests)
        {
            throw new TransientFetchException($"returned {statusCode}", statusCode);
        }
        if (!response.IsSuccessStatusCode)
        {
            throw new PermanentFetchException($"returned {statusCode}", statusCode);
        }

        // Checked before the body is downloaded, so a large video or PDF costs nothing.
        var contentType = response.Content.Headers.ContentType?.MediaType;
        if (!HtmlContentTypes.Contains(contentType, StringComparer.OrdinalIgnoreCase))
        {
            throw new NotHtmlException(contentType, statusCode);
        }
    }

    private async Task<string> ReadHtmlAsync(
        HttpResponseMessage response, int statusCode, CancellationToken cancellationToken)
    {
        await using var body = await response.Content.ReadAsStreamAsync(cancellationToken);
        using var content = new MemoryStream();
        var buffer = new byte[16 * 1024];
        int count;
        // Count the bytes ourselves: Content-Length can be missing or wrong, and the body can be compressed.
        while ((count = await body.ReadAsync(buffer, cancellationToken)) > 0)
        {
            content.Write(buffer, 0, count);
            if (content.Length > _options.MaxPageSizeBytes)
            {
                throw new PermanentFetchException($"is larger than {_options.MaxPageSizeBytes} bytes", statusCode);
            }
        }

        content.Position = 0;
        using var reader = new StreamReader(content, GetEncoding(response));
        return await reader.ReadToEndAsync(cancellationToken);
    }

    private static Encoding GetEncoding(HttpResponseMessage response)
    {
        try
        {
            var charset = response.Content.Headers.ContentType?.CharSet?.Trim('"');
            return string.IsNullOrEmpty(charset) ? Encoding.UTF8 : Encoding.GetEncoding(charset);
        }
        catch (ArgumentException)
        {
            return Encoding.UTF8; // the site sent an unknown charset
        }
    }

    private void LogFailure(Uri url, int? statusCode, int attempt, bool isTransient, string error) =>
        logger.LogWarning(
            "PageFetchFailed {url} {statusCode} {attempt} {transient} {error}",
            url, statusCode, attempt, isTransient, error);
}
