using System.Diagnostics.Metrics;

namespace Crawler.Core;

/// <summary>Our metrics (DESIGN.md 6c). Exposed at /metrics.</summary>
public static class CrawlerMetrics
{
    public const string MeterName = "Crawler";

    private static readonly Meter Meter = new(MeterName);
    private static long _outboxPending;

    public static readonly Counter<long> JobsCreated = Meter.CreateCounter<long>("crawler_jobs_created_total");

    /// <summary>Tag: status (Completed / Failed).</summary>
    public static readonly Counter<long> JobsFinished = Meter.CreateCounter<long>("crawler_jobs_finished_total");
    public static readonly Histogram<double> JobDuration =
        Meter.CreateHistogram<double>("crawler_job_duration_seconds");

    /// <summary>Tag: result (ok / error).</summary>
    public static readonly Counter<long> PagesCrawled = Meter.CreateCounter<long>("crawler_pages_crawled_total");
    public static readonly Histogram<double> PageFetchDuration =
        Meter.CreateHistogram<double>("crawler_page_fetch_duration_ms");
    public static readonly Counter<long> FetchRetries = Meter.CreateCounter<long>("crawler_fetch_retries_total");

    /// <summary>Tag: reason (poison / attempts).</summary>
    public static readonly Counter<long> DlqMessages = Meter.CreateCounter<long>("crawler_dlq_messages_total");

    /// <summary>
    /// Called by the API at startup. The worker has no outbox, so it must not report this gauge.
    /// </summary>
    public static void RegisterOutboxGauge() =>
        Meter.CreateObservableGauge("crawler_outbox_pending", () => Interlocked.Read(ref _outboxPending));

    public static void SetOutboxPending(long count) => Interlocked.Exchange(ref _outboxPending, count);
}
