using System.ComponentModel.DataAnnotations;

namespace Crawler.Core.Options;

/// <summary>The "Crawler" section of appsettings.json (DESIGN.md 6e).</summary>
public class CrawlerOptions
{
    public const string Section = "Crawler";

    [Range(0, int.MaxValue)]
    public int DefaultMaxDepth { get; set; } = 2;

    // Not more than 30: the JSON serializer allows 64 nested levels, and each tree level uses two.
    [Range(0, 30)]
    public int MaxAllowedDepth { get; set; } = 5;

    /// <summary>Not more than the size of the database column (ColumnLimits.Url).</summary>
    [Range(1, ColumnLimits.Url)]
    public int MaxUrlLength { get; set; } = 2048;

    [Range(1, 100_000)]
    public int MaxPagesPerJob { get; set; } = 200;

    [Range(1, 1440)]
    public int JobTimeoutMinutes { get; set; } = 10;

    /// <summary>A dead worker loses its job after this time (DESIGN.md 5b).</summary>
    [Range(6, 1800)] // the limits that Kafka allows for a session
    public int LeaseSeconds { get; set; } = 30;

    [Range(1, 3600)]
    public int LeaseRenewSeconds { get; set; } = 10;

    /// <summary>The time limit of one attempt, including redirects and reading the body.</summary>
    [Range(1, 300)]
    public int HttpTimeoutSeconds { get; set; } = 10;

    /// <summary>Extra attempts after the first one.</summary>
    [Range(0, 10)]
    public int HttpRetryCount { get; set; } = 3;

    /// <summary>The wait before the first retry. It doubles every time: 1s, 2s, 4s.</summary>
    [Range(0, 60_000)]
    public int HttpRetryBaseDelayMs { get; set; } = 1000;

    [Range(0, 20)]
    public int MaxRedirects { get; set; } = 5;

    [Range(1, 100_000_000)]
    public int MaxPageSizeBytes { get; set; } = 2 * 1024 * 1024;

    /// <summary>Some sites reject requests without a user agent.</summary>
    [Required]
    public string UserAgent { get; set; } = "WebCrawler/1.0";
}
