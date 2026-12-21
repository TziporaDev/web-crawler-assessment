using System.ComponentModel.DataAnnotations;

namespace Crawler.Core.Options;

/// <summary>The "Outbox" section of appsettings.json (DESIGN.md 6e).</summary>
public class OutboxOptions
{
    public const string Section = "Outbox";

    [Range(1, 3600)]
    public int PollIntervalSeconds { get; set; } = 1;

    /// <summary>The most messages to publish in one poll.</summary>
    [Range(1, 1000)]
    public int BatchSize { get; set; } = 50;
}
