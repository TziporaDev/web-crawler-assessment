namespace Crawler.Core;

// All our errors, see docs/DESIGN.md section 6d.

/// <summary>Base class of all our errors.</summary>
public abstract class CrawlerException(string message, Exception? innerException = null)
    : Exception(message, innerException);

/// <summary>Bad URL or maxDepth. API: 400.</summary>
public class InvalidCrawlRequestException(string message) : CrawlerException(message);

/// <summary>Unknown jobId. API: 404.</summary>
public class JobNotFoundException(Guid jobId) : CrawlerException($"Job {jobId} does not exist")
{
    public Guid JobId { get; } = jobId;
}

/// <summary>
/// Base class of the errors of one page download. The message continues the word "Page" ("returned 404").
/// The worker catches this type: every kind of fetch error is saved on the page in the same way.
/// </summary>
/// <param name="statusCode">Null when there was no HTTP response (timeout, network error).</param>
public abstract class FetchException(string message, int? statusCode = null, Exception? innerException = null)
    : CrawlerException(message, innerException)
{
    public int? StatusCode { get; } = statusCode;
}

/// <summary>Timeout, 5xx, 429 or network error. The fetcher retries with backoff; this is the error after the last retry.</summary>
public class TransientFetchException(string message, int? statusCode = null, Exception? innerException = null)
    : FetchException(message, statusCode, innerException);

/// <summary>404, 403 or a blocked address. Worker: save the page with an error and continue.</summary>
public class PermanentFetchException(string message, int? statusCode = null)
    : FetchException(message, statusCode);

/// <summary>The message can't be parsed or is invalid. Worker: straight to the DLQ.</summary>
public class PoisonMessageException(string message, Exception? innerException = null)
    : CrawlerException(message, innerException);

/// <summary>The page exists, but it is not HTML (for example a PDF), so it has no links.</summary>
public class NotHtmlException(string? contentType, int statusCode)
    : PermanentFetchException($"is not HTML ({contentType ?? "no content type"})", statusCode);
