using Confluent.Kafka;
using Crawler.Core.Options;
using Crawler.Infrastructure.Messaging;
using Microsoft.Extensions.Options;

namespace Crawler.Worker.Messaging;

/// <summary>Reads crawl-jobs, one message at a time, and commits the offset only after the message is handled.</summary>
public class CrawlJobConsumer(
    CrawlJobHandler handler,
    KafkaTopicCreator topics,
    IOptions<KafkaOptions> kafkaOptions,
    IOptions<CrawlerOptions> crawlerOptions,
    ILogger<CrawlJobConsumer> logger) : BackgroundService
{
    private readonly KafkaOptions _kafka = kafkaOptions.Value;

    // Consume() blocks its thread, so run the loop on another one and let the host start.
    protected override Task ExecuteAsync(CancellationToken stoppingToken) =>
        Task.Run(() => RunAsync(stoppingToken), stoppingToken);

    private async Task RunAsync(CancellationToken stoppingToken)
    {
        await RetryUntilDoneAsync("TopicCreationFailed", () => topics.EnsureCreatedAsync(), stoppingToken);

        using var consumer = CreateConsumer();
        consumer.Subscribe(_kafka.Topic);
        try
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                await ConsumeOneAsync(consumer, stoppingToken);
            }
        }
        finally
        {
            consumer.Close(); // leave the group now, so another worker gets the partitions at once
        }
    }

    private async Task ConsumeOneAsync(IConsumer<string?, string?> consumer, CancellationToken stoppingToken)
    {
        ConsumeResult<string?, string?> message;
        try
        {
            message = consumer.Consume(stoppingToken);
        }
        catch (ConsumeException exception) when (!exception.Error.IsFatal)
        {
            logger.LogWarning("ConsumeFailed {error}", exception.Error.Reason);
            return;
        }

        // For example SQL Server or the DLQ is down: keep the message and try again, it must not be lost.
        await RetryUntilDoneAsync(
            "MessageHandlingFailed",
            () => handler.HandleAsync(message.Message.Key, message.Message.Value, stoppingToken),
            stoppingToken);

        try
        {
            consumer.Commit(message);
        }
        catch (KafkaException exception) when (!exception.Error.IsFatal)
        {
            // The message comes again, and is skipped because the job is finished.
            logger.LogWarning("CommitFailed {error}", exception.Error.Reason);
        }
    }

    private async Task RetryUntilDoneAsync(string failureEvent, Func<Task> action, CancellationToken stoppingToken)
    {
        while (true)
        {
            try
            {
                await action();
                return;
            }
            catch (Exception exception) when (!stoppingToken.IsCancellationRequested)
            {
                logger.LogError(exception, "{event}", failureEvent);
            }
            await Task.Delay(TimeSpan.FromSeconds(_kafka.RetryDelaySeconds), stoppingToken);
        }
    }

    private IConsumer<string?, string?> CreateConsumer()
    {
        // Longer than the longest job: otherwise Kafka thinks that this worker is dead.
        var maxPollInterval = TimeSpan.FromMinutes(crawlerOptions.Value.JobTimeoutMinutes + 5);
        var config = new ConsumerConfig
        {
            BootstrapServers = _kafka.BootstrapServers,
            GroupId = _kafka.ConsumerGroup,
            AutoOffsetReset = AutoOffsetReset.Earliest, // read messages from before the first start
            EnableAutoCommit = false,
            MaxPollIntervalMs = (int)maxPollInterval.TotalMilliseconds,
            // A dead worker loses its messages when it loses its lease
            SessionTimeoutMs = crawlerOptions.Value.LeaseSeconds * 1000
        };
        return new ConsumerBuilder<string?, string?>(config).UseLogger(logger).Build();
    }
}
