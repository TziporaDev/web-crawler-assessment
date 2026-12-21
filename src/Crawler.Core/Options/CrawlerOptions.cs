using System.ComponentModel.DataAnnotations;

namespace Crawler.Core.Options;

/// <summary>The "Crawler" section of appsettings.json (DESIGN.md 6e).</summary>
public class CrawlerOptions
{
    public const string Section = "Crawler";

    [Range(0, int.MaxValue)]
    public int DefaultMaxDepth { get; set; } = 2;

    [Range(0, int.MaxValue)]
    public int MaxAllowedDepth { get; set; } = 5;
}
