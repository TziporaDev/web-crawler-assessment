using Confluent.Kafka;
using Microsoft.Extensions.Logging;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Sends the Kafka client's own messages to our JSON logs. By default it writes plain text to stderr.</summary>
public static class KafkaLogging
{
    public static ProducerBuilder<TKey, TValue> UseLogger<TKey, TValue>(
        this ProducerBuilder<TKey, TValue> builder, ILogger logger) => builder
        .SetErrorHandler((_, error) => LogError(logger, error))
        .SetLogHandler((_, message) => logger.LogDebug("KafkaClientLog {log}", message.Message));

    public static ConsumerBuilder<TKey, TValue> UseLogger<TKey, TValue>(
        this ConsumerBuilder<TKey, TValue> builder, ILogger logger) => builder
        .SetErrorHandler((_, error) => LogError(logger, error))
        .SetLogHandler((_, message) => logger.LogDebug("KafkaClientLog {log}", message.Message));

    // The client reports every failed connection attempt. Warn only when no broker is left.
    private static void LogError(ILogger logger, Error error) => logger.Log(
        error.IsFatal || error.Code == ErrorCode.Local_AllBrokersDown ? LogLevel.Warning : LogLevel.Debug,
        "KafkaClientError {error}", error.Reason);
}
