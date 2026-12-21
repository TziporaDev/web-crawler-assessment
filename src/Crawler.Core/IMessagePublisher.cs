namespace Crawler.Core;

public interface IMessagePublisher
{
    /// <summary>Returns when the broker has saved the message. Throws when it did not.</summary>
    Task PublishAsync(
        string topic, string key, string payload, IReadOnlyDictionary<string, string> headers,
        CancellationToken cancellationToken);
}
