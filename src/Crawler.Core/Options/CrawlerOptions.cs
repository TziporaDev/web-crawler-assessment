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
}
