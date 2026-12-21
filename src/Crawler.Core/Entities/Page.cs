using System.Security.Cryptography;
using System.Text;

namespace Crawler.Core.Entities;

/// <summary>A URL found in a job. External pages are stored too, but never crawled.</summary>
public class Page : AuditableEntity
{
    private string _normalizedUrl = "";

    public long Id { get; set; }
    public Guid JobId { get; set; }

    /// <summary>Setting the URL also sets <see cref="UrlHash"/>, so they always match.</summary>
    public required string NormalizedUrl
    {
        get => _normalizedUrl;
        set
        {
            _normalizedUrl = value;
            UrlHash = HashUrl(value);
        }
    }

    public byte[] UrlHash { get; private set; } = [];

    /// <summary>The first page that linked here (BFS). Null for the start page.</summary>
    public long? DiscoveredFromPageId { get; set; }
    public int Depth { get; set; }
    public bool IsInternal { get; set; }
    public bool IsCrawled { get; set; }

    // Null until the page is fetched.
    public int? HttpStatus { get; set; }
    public int? OutgoingLinks { get; set; }
    public int? InternalLinks { get; set; }
    public decimal? DomainLinkRatio { get; set; }
    private string? _error;

    /// <summary>Cut to the column size, so a long exception message can never make the save fail.</summary>
    public string? Error
    {
        get => _error;
        set => _error = ColumnLimits.Truncate(value);
    }
    public int? FetchDurationMs { get; set; }

    /// <summary>SHA-256 (32 bytes): fits in an index key, a long URL does not.</summary>
    public static byte[] HashUrl(string normalizedUrl) =>
        SHA256.HashData(Encoding.UTF8.GetBytes(normalizedUrl));
}
