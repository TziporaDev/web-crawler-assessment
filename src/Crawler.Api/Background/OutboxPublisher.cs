using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Options;
using Microsoft.Extensions.Options;

namespace Crawler.Api.Background;

/// <summary>Sends the saved outbox messages to Kafka (DESIGN.md 4b).</summary>
public class OutboxPublisher(
    IServiceScopeFactory scopes,
    IMessagePublisher publisher,
    IOptions<OutboxOptions> options,
    TimeProvider clock,
    ILogger<OutboxPublisher> logger) : BackgroundService
{
    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        using var timer = new PeriodicTimer(TimeSpan.FromSeconds(options.Value.PollIntervalSeconds));
        while (await timer.WaitForNextTickAsync(stoppingToken))
        {
            try
            {
                await PublishPendingAsync(stoppingToken);
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                // For example SQL Server is down. An exception that leaves this method stops the whole API.
                logger.LogError(exception, "OutboxPollFailed");
            }
        }
    }

    /// <summary>One poll. If we crash before SentAt is saved, the message is sent again: the worker is idempotent.</summary>
    public async Task PublishPendingAsync(CancellationToken cancellationToken)
    {
        // This class is a singleton, but a DbContext lives for one unit of work: create a scope per poll.
        await using var scope = scopes.CreateAsyncScope();
        var outbox = scope.ServiceProvider.GetRequiredService<IOutboxRepository>();

        var messages = await outbox.GetUnsentAsync(options.Value.BatchSize, cancellationToken);
        // In parallel: one bad message does not delay the others, and when Kafka is down we wait only once.
        await Task.WhenAll(messages.Select(message => PublishAsync(message, cancellationToken)));
        await outbox.SaveChangesAsync(cancellationToken);

        CrawlerMetrics.SetOutboxPending(await outbox.CountUnsentAsync(cancellationToken));
    }

    private async Task PublishAsync(OutboxMessage message, CancellationToken cancellationToken)
    {
        using var logScope = logger.BeginScope(new Dictionary<string, object>
        {
            ["jobId"] = message.JobId,
            ["messageId"] = message.MessageId
        });

        message.Attempts++;
        var headers = new Dictionary<string, string>
        {
            ["correlationId"] = message.JobId.ToString(),
            ["messageId"] = message.MessageId.ToString(),
            ["attempt"] = message.Attempts.ToString()
        };

        try
        {
            await publisher.PublishAsync(
                message.Topic, message.JobId.ToString(), message.Payload, headers, cancellationToken);
            message.SentAt = clock.GetUtcNow().UtcDateTime;
            message.LastError = null;
            logger.LogInformation("OutboxMessagePublished {attempt}", message.Attempts);
        }
        catch (Exception exception) when (!cancellationToken.IsCancellationRequested)
        {
            message.LastError = exception.Message; // SentAt stays null, so the next poll tries again
            logger.LogWarning("OutboxPublishFailed {attempt} {error}", message.Attempts, exception.Message);
        }
    }
}
