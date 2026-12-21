using Confluent.Kafka;
using Crawler.Core;
using Crawler.Core.Options;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Messaging;

public static class KafkaExtensions
{
    /// <summary>Registers the Kafka producer and its health check. Used by the API and the worker.</summary>
    /// <param name="statusWhenDown">
    /// The API still works without Kafka (Degraded, thanks to the outbox). The worker does not (Unhealthy).
    /// </param>
    public static IServiceCollection AddCrawlerKafka(this IServiceCollection services, HealthStatus statusWhenDown)
    {
        services.AddOptions<KafkaOptions>()
            .BindConfiguration(KafkaOptions.Section)
            .ValidateDataAnnotations()
            .ValidateOnStart();

        // One producer for the whole application: it is thread-safe and keeps the connections open.
        services.AddSingleton(provider => CreateProducer(
            provider.GetRequiredService<IOptions<KafkaOptions>>().Value,
            provider.GetRequiredService<ILogger<KafkaMessagePublisher>>()));
        services.AddSingleton<IMessagePublisher, KafkaMessagePublisher>();

        services.AddHealthChecks().AddCheck<KafkaHealthCheck>("kafka", statusWhenDown);
        return services;
    }

    private static IProducer<string, string> CreateProducer(KafkaOptions options, ILogger logger)
    {
        var config = new ProducerConfig
        {
            BootstrapServers = options.BootstrapServers,
            Acks = Acks.All,
            EnableIdempotence = true, // the client's own retries do not create duplicates
            MessageTimeoutMs = options.RequestTimeoutSeconds * 1000
        };
        return new ProducerBuilder<string, string>(config).UseLogger(logger).Build();
    }
}
