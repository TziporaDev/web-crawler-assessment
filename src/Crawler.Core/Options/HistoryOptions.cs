using System.ComponentModel.DataAnnotations;

namespace Crawler.Core.Options;

/// <summary>The "History" section of appsettings.json: paging of the job list.</summary>
public class HistoryOptions
{
    public const string Section = "History";

    [Range(1, 1000)]
    public int DefaultPageSize { get; set; } = 20;

    [Range(1, 1000)]
    public int MaxPageSize { get; set; } = 100;
}
