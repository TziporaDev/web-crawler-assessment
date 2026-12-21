using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Messages;
using Crawler.Core.Options;
using Crawler.Worker.Crawling;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Messaging;

/// <summary>Processes one Kafka message: lease, retries and DLQ (DESIGN.md 5b, 5c).</summary>
public class CrawlJobHandler(
    IServiceScopeFactory scopes,
    IMessagePublisher publisher,
    IOptions<CrawlerOptions> crawlerOptions,
    IOptions<KafkaOptions> kafkaOptions,
    TimeProvider clock,
    ILogger<CrawlJobHandler> logger)
{
    private enum RunResult { Finished, LeaseLost, Failed }

    private readonly string _workerId = $"{Environment.MachineName}-{Guid.NewGuid():N}";
    private readonly TimeSpan _lease = TimeSpan.FromSeconds(crawlerOptions.Value.LeaseSeconds);
    private readonly int _maxAttempts = kafkaOptions.Value.MaxProcessingAttempts;

    /// <summary>
    /// Returns when the message is fully handled, so its offset can be committed.
    /// An exception means "not handled": do not commit.
    /// </summary>
    public async Task HandleAsync(string? key, string? payload, CancellationToken cancellationToken)
    {
        CrawlJobRequested message;
        try
        {
            message = CrawlJobRequested.Parse(payload);
        }
        catch (PoisonMessageException exception)
        {
            await HandlePoisonAsync(key, payload, exception.Message, cancellationToken);
            return;
        }

        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["jobId"] = message.JobId,
            ["messageId"] = message.MessageId
        });
        await ProcessAsync(message, payload!, cancellationToken);
    }

    private async Task ProcessAsync(CrawlJobRequested message, string payload, CancellationToken cancellationToken)
    {
        while (true)
        {
            // A new scope (and DbContext) for every attempt, so a failed one leaves nothing behind.
            await using var scope = scopes.CreateAsyncScope();
            var jobs = scope.ServiceProvider.GetRequiredService<IJobRepository>();

            var (status, job) = await jobs.TryClaimAsync(message.JobId, _workerId, _lease, cancellationToken);
            switch (status)
            {
                case ClaimStatus.NotFound:
                    await SendToDlqAsync(
                        message.JobId.ToString(), payload, message.MessageId, 0, "The job does not exist", "poison",
                        cancellationToken);
                    return;
                case ClaimStatus.Finished:
                    logger.LogInformation("DuplicateDeliverySkipped {status}", job!.Status);
                    return;
                case ClaimStatus.Busy:
                    // Do not skip: if the other worker is dead, this message is the only way to finish the job.
                    logger.LogInformation("WaitingForLease {leaseOwner} {leaseUntil}", job!.LeaseOwner, job.LeaseUntil);
                    await WaitForLeaseAsync(job, cancellationToken);
                    continue;
            }

            if (job!.Attempts > _maxAttempts)
            {
                // The last allowed attempt never came back: it took the worker down with it.
                await GiveUpAsync(message, payload, job, "the worker stopped unexpectedly", cancellationToken);
                return;
            }

            logger.LogInformation("JobStarted {attempt}", job.Attempts);
            var (result, error) = await RunAsync(scope.ServiceProvider, job, cancellationToken);
            if (result == RunResult.Finished)
            {
                return;
            }
            if (result == RunResult.Failed)
            {
                if (job.Attempts >= _maxAttempts)
                {
                    await GiveUpAsync(message, payload, job, error!, cancellationToken);
                    return;
                }
                await jobs.ReleaseAsync(job.Id, _workerId, refundAttempt: false, cancellationToken);
                await Task.Delay(TimeSpan.FromSeconds(kafkaOptions.Value.RetryDelaySeconds), cancellationToken);
            }
        }
    }

    private async Task<(RunResult Result, string? Error)> RunAsync(
        IServiceProvider services, Job job, CancellationToken cancellationToken)
    {
        using var crawl = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        var heartbeat = RenewLeaseUntilCanceledAsync(job.Id, crawl);
        try
        {
            await services.GetRequiredService<CrawlEngine>().RunAsync(job, crawl.Token);
            return (RunResult.Finished, null);
        }
        catch (Exception) when (cancellationToken.IsCancellationRequested)
        {
            // Shutdown: let another worker continue now instead of after the lease ends.
            await UseJobsAsync(jobs => jobs.ReleaseAsync(
                job.Id, _workerId, refundAttempt: true, CancellationToken.None));
            throw;
        }
        catch (Exception) when (crawl.IsCancellationRequested)
        {
            logger.LogWarning("LeaseLost");
            return (RunResult.LeaseLost, null);
        }
        catch (Exception exception)
        {
            logger.LogError(exception, "JobAttemptFailed {attempt}", job.Attempts);
            return (RunResult.Failed, exception.Message);
        }
        finally
        {
            await crawl.CancelAsync();
            await heartbeat;
        }
    }

    /// <summary>Cancels the crawl when another worker took the job. Never throws.</summary>
    private async Task RenewLeaseUntilCanceledAsync(Guid jobId, CancellationTokenSource crawl)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(crawlerOptions.Value.LeaseRenewSeconds));
        while (!crawl.IsCancellationRequested)
        {
            try
            {
                await timer.WaitForNextTickAsync(crawl.Token);
                // Not the crawl's DbContext: a DbContext cannot run two queries at the same time.
                if (!await UseJobsAsync(jobs => jobs.RenewLeaseAsync(jobId, _workerId, _lease, crawl.Token)))
                {
                    await crawl.CancelAsync();
                }
            }
            catch (Exception) when (crawl.IsCancellationRequested)
            {
                return;
            }
            catch (Exception exception)
            {
                logger.LogWarning("LeaseRenewFailed {error}", exception.Message); // try again on the next tick
            }
        }
    }

    private async Task<T> UseJobsAsync<T>(Func<IJobRepository, Task<T>> action)
    {
        await using var scope = scopes.CreateAsyncScope();
        return await action(scope.ServiceProvider.GetRequiredService<IJobRepository>());
    }

    private async Task WaitForLeaseAsync(Job job, CancellationToken cancellationToken)
    {
        var left = (job.LeaseUntil ?? DateTime.MinValue) - clock.GetUtcNow().UtcDateTime;
        // A little longer than the lease, and never a busy loop.
        await Task.Delay((left > TimeSpan.Zero ? left : TimeSpan.Zero) + TimeSpan.FromMilliseconds(200), cancellationToken);
    }

    private async Task HandlePoisonAsync(
        string? key, string? payload, string error, CancellationToken cancellationToken)
    {
        using var logScope = logger.BeginScope(new Dictionary<string, object?> { ["jobId"] = key });
        await SendToDlqAsync(key, payload, messageId: null, attempts: 0, error, "poison", cancellationToken);
        if (Guid.TryParse(key, out var jobId))
        {
            await UseJobsAsync(async jobs =>
            {
                await jobs.FailPendingAsync(jobId, $"The job message is invalid: {error}", cancellationToken);
                return true;
            });
        }
    }

    private async Task GiveUpAsync(
        CrawlJobRequested message, string payload, Job job, string error, CancellationToken cancellationToken)
    {
        // DLQ first: if we crash here, the job is claimed again and nothing is lost.
        await SendToDlqAsync(
            job.Id.ToString(), payload, message.MessageId, _maxAttempts, error, "attempts", cancellationToken);

        await using var scope = scopes.CreateAsyncScope();
        var statistics = await scope.ServiceProvider.GetRequiredService<IPageRepository>()
            .GetStatisticsAsync(job.Id, cancellationToken);
        // The exception text stays in the log and the DLQ: FailureReason is shown to the user.
        var reason = $"Processing failed after {_maxAttempts} attempts";
        await scope.ServiceProvider.GetRequiredService<IJobRepository>().FinishAsync(
            job.Id, _workerId, new JobResult(JobStatus.Failed, reason, statistics), cancellationToken);
        CrawlerMetrics.JobsFinished.Add(1, new KeyValuePair<string, object?>("status", nameof(JobStatus.Failed)));
        logger.LogError("JobFailed {reason}", reason);
    }

    private async Task SendToDlqAsync(
        string? key, string? payload, Guid? messageId, int attempts, string error, string reason,
        CancellationToken cancellationToken)
    {
        var headers = new Dictionary<string, string>
        {
            ["error"] = error,
            ["attempts"] = attempts.ToString(),
            ["originalTopic"] = kafkaOptions.Value.Topic,
            ["messageId"] = messageId?.ToString() ?? "",
            ["correlationId"] = key ?? ""
        };
        await publisher.PublishAsync(
            kafkaOptions.Value.DlqTopic, key ?? "", payload ?? "", headers, cancellationToken);

        CrawlerMetrics.DlqMessages.Add(1, new KeyValuePair<string, object?>("reason", reason));
        logger.LogError("MessageSentToDlq {attempts} {error}", attempts, error);
    }
}
