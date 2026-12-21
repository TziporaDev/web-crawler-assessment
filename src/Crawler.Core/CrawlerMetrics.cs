using System.Diagnostics.Metrics;

namespace Crawler.Core;

/// <summary>Our metrics (DESIGN.md 6c). Exposed at /metrics.</summary>
public static class CrawlerMetrics
{
    public const string MeterName = "Crawler";

    private static readonly Meter Meter = new(MeterName);

    public static readonly Counter<long> JobsCreated = Meter.CreateCounter<long>("crawler_jobs_created_total");
}
