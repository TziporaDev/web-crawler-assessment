using Confluent.Kafka;
using Confluent.Kafka.Admin;
using Crawler.Core.Options;
using Microsoft.Extensions.Options;

namespace Crawler.Infrastructure.Messaging;

/// <summary>Creates our topics. Without it, Kafka would create them with one partition.</summary>
public class KafkaTopicCreator(IProducer<string, string> producer, IOptions<KafkaOptions> options)
{
    public async Task EnsureCreatedAsync()
    {
        var kafka = options.Value;
        using var admin = new DependentAdminClientBuilder(producer.Handle).Build();
        try
        {
            await admin.CreateTopicsAsync(
            [
                new TopicSpecification { Name = kafka.Topic, NumPartitions = kafka.Partitions },
                new TopicSpecification { Name = kafka.DlqTopic, NumPartitions = 1 }
            ],
            new CreateTopicsOptions { RequestTimeout = TimeSpan.FromSeconds(kafka.RequestTimeoutSeconds) });
        }
        catch (CreateTopicsException exception)
            when (exception.Results.All(result =>
                result.Error.Code is ErrorCode.NoError or ErrorCode.TopicAlreadyExists))
        {
            // Another worker, or an earlier start, created them.
        }
    }
}
