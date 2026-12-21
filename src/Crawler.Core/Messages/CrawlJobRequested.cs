using System.Text.Json;

namespace Crawler.Core.Messages;

/// <summary>The Kafka message, schema v1 (DESIGN.md section 4).</summary>
public record CrawlJobRequested(
    Guid MessageId, Guid JobId, string Url, int MaxDepth, DateTime RequestedAt, int SchemaVersion)
{
    public const int CurrentVersion = 1;

    private static readonly JsonSerializerOptions CamelCase = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, CamelCase);

    /// <exception cref="PoisonMessageException">Nobody can process this message.</exception>
    public static CrawlJobRequested Parse(string? json)
    {
        CrawlJobRequested? message;
        try
        {
            message = JsonSerializer.Deserialize<CrawlJobRequested>(json ?? "", CamelCase);
        }
        catch (JsonException exception)
        {
            throw new PoisonMessageException("The message is not valid JSON", exception);
        }

        if (message is null || message.JobId == Guid.Empty)
        {
            throw new PoisonMessageException("The message has no jobId");
        }
        if (message.SchemaVersion != CurrentVersion)
        {
            throw new PoisonMessageException($"Unknown schema version {message.SchemaVersion}");
        }
        return message;
    }
}
