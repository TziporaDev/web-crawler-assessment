using System.Diagnostics.Metrics;

namespace Crawler.Core;

/// <summary>Our metrics (DESIGN.md 6c). Exposed at /metrics.</summary>
public static class CrawlerMetrics
{
    public const string MeterName = "Crawler";

    private static readonly Meter Meter = new(MeterName);
    private static long _outboxPending;

    public static readonly Counter<long> JobsCreated = Meter.CreateCounter<long>("crawler_jobs_created_total");

    /// <summary>
    /// Called by the API at startup. The worker has no outbox, so it must not report this gauge.
    /// </summary>
    public static void RegisterOutboxGauge() =>
        Meter.CreateObservableGauge("crawler_outbox_pending", () => Interlocked.Read(ref _outboxPending));

    public static void SetOutboxPending(long count) => Interlocked.Exchange(ref _outboxPending, count);
}
