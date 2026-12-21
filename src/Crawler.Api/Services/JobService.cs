using Crawler.Api.Models;
using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Messages;
using Crawler.Core.Options;
using Microsoft.Extensions.Options;

namespace Crawler.Api.Services;

public class JobService(
    IJobRepository jobs,
    IPageRepository pages,
    IOptions<CrawlerOptions> crawlerOptions,
    IOptions<KafkaOptions> kafkaOptions,
    IOptions<HistoryOptions> historyOptions,
    TimeProvider clock,
    ILogger<JobService> logger)
{
    public async Task<Guid> CreateAsync(CreateJobRequest request, CancellationToken cancellationToken)
    {
        var (url, maxDepth) = CrawlRequestValidator.Validate(request.Url, request.MaxDepth, crawlerOptions.Value);

        var job = new Job
        {
            Id = SequentialGuid.Next(), // always a new job, even for a URL that was crawled before
            Url = request.Url!.Trim(),
            StartHost = url.Host,
            MaxDepth = maxDepth
        };
        using var scope = logger.BeginScope(new Dictionary<string, object> { ["jobId"] = job.Id });

        await jobs.AddAsync(job, CreateMessage(job), cancellationToken);

        CrawlerMetrics.JobsCreated.Add(1);
        logger.LogInformation("JobCreated {url} {maxDepth}", job.Url, job.MaxDepth);
        return job.Id;
    }

    public async Task<JobResponse> GetAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await jobs.FindAsync(jobId, cancellationToken) ?? throw new JobNotFoundException(jobId);
        var duration = job.CompletedAt - job.StartedAt; // null until the job is finished

        return new JobResponse(
            job.Id, job.Url, job.MaxDepth, job.Status, job.CreatedAt, job.StartedAt, job.CompletedAt,
            job.PagesCrawled, job.PagesFailed, (long?)duration?.TotalMilliseconds, job.AverageRatio,
            job.LimitReached, job.FailureReason);
    }

    public async Task<TreeNode> GetTreeAsync(Guid jobId, CancellationToken cancellationToken)
    {
        var job = await jobs.FindAsync(jobId, cancellationToken) ?? throw new JobNotFoundException(jobId);

        // Edges first: while the worker is running, every page of a saved edge already exists.
        var edges = await pages.GetEdgesAsync(jobId, cancellationToken);
        var allPages = await pages.GetPagesAsync(jobId, cancellationToken);

        // Nothing crawled yet: only the start URL, so the UI always gets the same shape.
        return TreeBuilder.Build(allPages, edges)
            ?? new TreeNode(job.Url, null, IsInternal: true, IsCrawled: false, null, null, [], []);
    }

    public async Task<PagedResponse<JobSummary>> GetHistoryAsync(
        int page, int? requestedPageSize, CancellationToken cancellationToken)
    {
        var maxPageSize = historyOptions.Value.MaxPageSize;
        var pageSize = requestedPageSize ?? historyOptions.Value.DefaultPageSize;
        if (pageSize < 1 || pageSize > maxPageSize)
        {
            throw new InvalidCrawlRequestException($"pageSize must be between 1 and {maxPageSize}.");
        }

        var skip = (page - 1L) * pageSize; // long, because a huge page number overflows an int
        if (page < 1 || skip > int.MaxValue)
        {
            throw new InvalidCrawlRequestException("page must be 1 or more, and not too large.");
        }

        var items = await jobs.GetHistoryAsync((int)skip, pageSize, cancellationToken);
        var total = await jobs.CountAsync(cancellationToken);
        return new PagedResponse<JobSummary>(items.Select(ToSummary).ToList(), page, pageSize, total);
    }

    private static JobSummary ToSummary(Job job) => new(
        job.Id, job.Url, job.Status, job.CreatedAt, job.StartedAt, job.CompletedAt, job.PagesCrawled);

    private OutboxMessage CreateMessage(Job job)
    {
        var message = new CrawlJobRequested(
            Guid.NewGuid(), job.Id, job.Url, job.MaxDepth, clock.GetUtcNow().UtcDateTime,
            CrawlJobRequested.CurrentVersion);

        return new OutboxMessage
        {
            MessageId = message.MessageId,
            JobId = job.Id,
            Topic = kafkaOptions.Value.Topic,
            Payload = message.ToJson()
        };
    }
}
