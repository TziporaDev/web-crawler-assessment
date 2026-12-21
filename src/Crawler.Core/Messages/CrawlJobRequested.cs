using System.Text.Json;

namespace Crawler.Core.Messages;

/// <summary>The Kafka message, schema v1 (DESIGN.md section 4).</summary>
public record CrawlJobRequested(
    Guid MessageId, Guid JobId, string Url, int MaxDepth, DateTime RequestedAt, int SchemaVersion = 1)
{
    private static readonly JsonSerializerOptions CamelCase = new(JsonSerializerDefaults.Web);

    public string ToJson() => JsonSerializer.Serialize(this, CamelCase);
}
