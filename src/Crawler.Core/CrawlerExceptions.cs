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

/// <summary>Timeout, 5xx, 429 or network error. Worker: retry with backoff.</summary>
/// <param name="statusCode">Null when there was no HTTP response (timeout, network error).</param>
public class TransientFetchException(string message, int? statusCode = null, Exception? innerException = null)
    : CrawlerException(message, innerException)
{
    public int? StatusCode { get; } = statusCode;
}

/// <summary>404, 403 or a blocked address. Worker: save the page with an error and continue.</summary>
public class PermanentFetchException(string message, int? statusCode = null)
    : CrawlerException(message)
{
    public int? StatusCode { get; } = statusCode;
}

/// <summary>The message can't be parsed or is invalid. Worker: straight to the DLQ.</summary>
public class PoisonMessageException(string message, Exception? innerException = null)
    : CrawlerException(message, innerException);

/// <summary>The page exists, but it is not HTML (for example a PDF), so it has no links.</summary>
public class NotHtmlException(string? contentType, int statusCode)
    : PermanentFetchException($"is not HTML ({contentType ?? "no content type"})", statusCode);
