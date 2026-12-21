using Crawler.Api.Models;
using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Messages;
using Crawler.Core.Options;
using Microsoft.Extensions.Options;

namespace Crawler.Api.Services;

public class JobService(
    IJobRepository jobs,
    IOptions<CrawlerOptions> crawlerOptions,
    IOptions<KafkaOptions> kafkaOptions,
    TimeProvider clock,
    ILogger<JobService> logger)
{
    public async Task<Guid> CreateAsync(CreateJobRequest request, CancellationToken cancellationToken)
    {
        var (url, maxDepth) = CrawlRequestValidator.Validate(request.Url, request.MaxDepth, crawlerOptions.Value);

        var job = new Job
        {
            Id = Guid.NewGuid(), // always a new job, even for a URL that was crawled before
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
        var averageRatio = await jobs.GetAverageRatioAsync(jobId, cancellationToken);
        var duration = job.CompletedAt - job.StartedAt; // null until the job is finished

        return new JobResponse(
            job.Id, job.Url, job.MaxDepth, job.Status, job.CreatedAt, job.StartedAt, job.CompletedAt,
            job.PagesCrawled, job.PagesFailed, (long?)duration?.TotalMilliseconds, averageRatio, job.FailureReason);
    }

    private OutboxMessage CreateMessage(Job job)
    {
        var message = new CrawlJobRequested(
            Guid.NewGuid(), job.Id, job.Url, job.MaxDepth, clock.GetUtcNow().UtcDateTime);

        return new OutboxMessage
        {
            MessageId = message.MessageId,
            JobId = job.Id,
            Topic = kafkaOptions.Value.Topic,
            Payload = message.ToJson()
        };
    }
}
