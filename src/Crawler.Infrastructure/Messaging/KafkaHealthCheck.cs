using Confluent.Kafka;
using Crawler.Core.Options;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Healthy when a broker answers. Reuses the producer's connection.</summary>
public class KafkaHealthCheck(IProducer<string, string> producer, IOptions<KafkaOptions> options) : IHealthCheck
{
    public async Task<HealthCheckResult> CheckHealthAsync(
        HealthCheckContext context, CancellationToken cancellationToken = default)
    {
        try
        {
            using var admin = new DependentAdminClientBuilder(producer.Handle).Build();
            var timeout = TimeSpan.FromSeconds(options.Value.RequestTimeoutSeconds);
            // GetMetadata blocks its thread, so run it on another one.
            await Task.Run(() => admin.GetMetadata(timeout), cancellationToken);
            return HealthCheckResult.Healthy();
        }
        catch (KafkaException exception)
        {
            return new HealthCheckResult(context.Registration.FailureStatus, "Kafka does not answer.", exception);
        }
    }
}
