using System.Text;
using Confluent.Kafka;
using Crawler.Core;

namespace Crawler.Infrastructure.Messaging;

public class KafkaMessagePublisher(IProducer<string, string> producer) : IMessagePublisher
{
    public Task PublishAsync(
        string topic, string key, string payload, IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken)
    {
        var message = new Message<string, string> { Key = key, Value = payload, Headers = [] };
        foreach (var (name, value) in headers)
        {
            message.Headers.Add(name, Encoding.UTF8.GetBytes(value));
        }

        return producer.ProduceAsync(topic, message, cancellationToken);
    }
}
