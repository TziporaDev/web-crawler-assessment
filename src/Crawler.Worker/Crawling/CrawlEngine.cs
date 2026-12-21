using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Options;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Crawling;

/// <summary>Crawls one claimed job, level by level (BFS), and saves its result.</summary>
public class CrawlEngine(
    IPageFetcher fetcher,
    IPageRepository pages,
    IJobRepository jobs,
    IOptions<CrawlerOptions> options,
    TimeProvider clock,
    ILogger<CrawlEngine> logger)
{
    private record CrawlOutcome(string? FailureReason = null, bool LimitReached = false);

    /// <summary>Safe to run again after a crash: it continues from the saved pages.</summary>
    public async Task RunAsync(Job job, CancellationToken cancellationToken)
    {
        var outcome = await CrawlWithTimeLimitAsync(job, cancellationToken);

        // Counted from the table, so running a job twice cannot count a page twice.
        var statistics = await pages.GetStatisticsAsync(job.Id, cancellationToken);
        var status = outcome.FailureReason is null ? JobStatus.Completed : JobStatus.Failed;
        var result = new JobResult(status, outcome.FailureReason, statistics, outcome.LimitReached);
        if (await jobs.FinishAsync(job.Id, job.LeaseOwner!, result, cancellationToken))
        {
            Report(job, result);
        }
    }

    private async Task<CrawlOutcome> CrawlWithTimeLimitAsync(Job job, CancellationToken cancellationToken)
    {
        // The timer comes from the TimeProvider, so a test can move the clock instead of waiting 10 minutes.
        using var timeLimit = new CancellationTokenSource(TimeSpan.FromMinutes(options.Value.JobTimeoutMinutes), clock);
        using var shutdown = cancellationToken.Register(timeLimit.Cancel); // a stop of the worker also stops the crawl
        try
        {
            return await CrawlAsync(job, timeLimit.Token);
        }
        // Any exception type: a canceled SQL command does not always throw OperationCanceledException.
        catch (Exception) when (timeLimit.IsCancellationRequested && !cancellationToken.IsCancellationRequested)
        {
            return new CrawlOutcome("Job time limit reached");
        }
    }

    private async Task<CrawlOutcome> CrawlAsync(Job job, CancellationToken cancellationToken)
    {
        // The API checked the URL before it created the job.
        var startUrl = UrlNormalizer.Normalize(job.Url)
            ?? throw new InvalidCrawlRequestException($"Job {job.Id} has an invalid URL.");
        await pages.EnsureStartPageAsync(job.Id, startUrl.AbsoluteUri, cancellationToken);

        var saved = await pages.GetPagesAsync(job.Id, cancellationToken);
        var frontier = new Queue<Page>(saved
            .Where(page => IsWaiting(page, job.MaxDepth))
            .OrderBy(page => page.Depth).ThenBy(page => page.Id));
        var visitedUrls = saved.Where(IsVisited).Select(page => page.NormalizedUrl).ToHashSet();
        var crawled = saved.Count(page => page.IsCrawled);
        var failed = saved.Count(page => IsVisited(page) && !page.IsCrawled);

        while (frontier.TryDequeue(out var page))
        {
            // Failed pages count too: a site full of broken links must also stop.
            if (crawled + failed >= options.Value.MaxPagesPerJob)
            {
                return new CrawlOutcome(LimitReached: true);
            }

            var links = await VisitAsync(job, page, visitedUrls, cancellationToken);
            foreach (var discovered in await pages.SaveVisitAsync(page, links, cancellationToken))
            {
                if (IsWaiting(discovered, job.MaxDepth))
                {
                    frontier.Enqueue(discovered);
                }
            }

            if (page.IsCrawled)
            {
                crawled++;
            }
            else
            {
                failed++;
            }
            await jobs.UpdateProgressAsync(job.Id, job.LeaseOwner!, crawled, failed, cancellationToken);

            if (page is { DiscoveredFromPageId: null, IsCrawled: false })
            {
                return new CrawlOutcome($"Start page {page.Error}");
            }
        }

        return new CrawlOutcome();
    }

    private static bool IsVisited(Page page) => page.IsCrawled || page.Error is not null;

    private static bool IsWaiting(Page page, int maxDepth) =>
        page.IsInternal && page.Depth <= maxDepth && !IsVisited(page);

    /// <summary>Fetches the page and fills its result columns. An error is a result too: it is saved on the page.</summary>
    private async Task<IReadOnlyList<PageLink>> VisitAsync(
        Job job, Page page, HashSet<string> visitedUrls, CancellationToken cancellationToken)
    {
        var started = clock.GetTimestamp();
        IReadOnlyList<Uri> links = [];
        try
        {
            links = await FetchAsync(job, page, visitedUrls, cancellationToken);
        }
        catch (NotHtmlException exception) when (page.DiscoveredFromPageId is null)
        {
            // The start page works, it only has no links: the job is Completed with ratio 0.
            SetCrawled(page, exception.StatusCode, new DomainLinkRatio(0, 0));
            page.Error = exception.Message;
        }
        catch (FetchException exception) // permanent or transient (after the retries): the same result
        {
            (page.HttpStatus, page.Error) = (exception.StatusCode, exception.Message);
        }
        visitedUrls.Add(page.NormalizedUrl);
        page.FetchDurationMs = (int)clock.GetElapsedTime(started).TotalMilliseconds;

        CrawlerMetrics.PagesCrawled.Add(1, new KeyValuePair<string, object?>(
            "result", page.IsCrawled ? "ok" : "error"));
        if (page.IsCrawled)
        {
            logger.LogDebug(
                "PageCrawled {url} {depth} {statusCode} {durationMs} {links} {ratio}",
                page.NormalizedUrl, page.Depth, page.HttpStatus, page.FetchDurationMs, page.OutgoingLinks,
                page.DomainLinkRatio);
        }

        // A link that does not fit in the column is counted in the ratio, but it is not stored as a page.
        return links
            .Where(link => link.AbsoluteUri.Length <= ColumnLimits.Url)
            .Select(link => new PageLink(link.AbsoluteUri, DomainLinkRatio.IsInternal(link, job.StartHost)))
            .ToList();
    }

    private async Task<IReadOnlyList<Uri>> FetchAsync(
        Job job, Page page, HashSet<string> visitedUrls, CancellationToken cancellationToken)
    {
        var isStartPage = page.DiscoveredFromPageId is null;
        if (visitedUrls.Contains(page.NormalizedUrl))
        {
            throw new PermanentFetchException("was already crawled: another page redirected to it");
        }

        // Only the start page may redirect to another host (example.com -> www.example.com).
        var fetched = await fetcher.FetchAsync(
            new Uri(page.NormalizedUrl), isStartPage ? null : job.StartHost, cancellationToken);
        var finalUrl = UrlNormalizer.Normalize(fetched.FinalUrl.AbsoluteUri)!;

        if (isStartPage)
        {
            if (finalUrl.AbsoluteUri.Length > ColumnLimits.Url)
            {
                throw new PermanentFetchException($"redirected to a URL longer than {ColumnLimits.Url} characters");
            }
            page.NormalizedUrl = finalUrl.AbsoluteUri; // so links back to the home page find it
            if (!DomainLinkRatio.IsInternal(finalUrl, job.StartHost))
            {
                job.StartHost = finalUrl.Host;
                await jobs.SetStartHostAsync(job.Id, job.LeaseOwner!, job.StartHost, cancellationToken);
            }
        }
        else if (finalUrl.AbsoluteUri != page.NormalizedUrl && !visitedUrls.Add(finalUrl.AbsoluteUri))
        {
            throw new PermanentFetchException($"redirected to a page that was already crawled ({finalUrl})");
        }

        var links = LinkExtractor.Extract(fetched.Html, fetched.FinalUrl);
        SetCrawled(page, fetched.StatusCode, DomainLinkRatio.Calculate(links, job.StartHost));
        return links;
    }

    private static void SetCrawled(Page page, int? statusCode, DomainLinkRatio ratio)
    {
        page.IsCrawled = true;
        page.HttpStatus = statusCode;
        page.OutgoingLinks = ratio.TotalLinks;
        page.InternalLinks = ratio.InternalLinks;
        page.DomainLinkRatio = ratio.Value;
    }

    private void Report(Job job, JobResult result)
    {
        var duration = clock.GetUtcNow().UtcDateTime - job.StartedAt!.Value;
        var statusTag = new KeyValuePair<string, object?>("status", result.Status.ToString());
        CrawlerMetrics.JobsFinished.Add(1, statusTag);
        CrawlerMetrics.JobDuration.Record(duration.TotalSeconds, statusTag);

        if (result.Status == JobStatus.Failed)
        {
            logger.LogError("JobFailed {reason}", result.FailureReason);
            return;
        }
        logger.LogInformation(
            "JobCompleted {pagesCrawled} {pagesFailed} {durationMs} {limitReached}",
            result.Statistics.Crawled, result.Statistics.Failed, (long)duration.TotalMilliseconds, result.LimitReached);
    }
}
