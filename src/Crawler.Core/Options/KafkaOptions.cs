using System.ComponentModel.DataAnnotations;

namespace Crawler.Core.Options;

/// <summary>The "Kafka" section of appsettings.json (DESIGN.md 6e).</summary>
public class KafkaOptions
{
    public const string Section = "Kafka";

    [Required]
    public string BootstrapServers { get; set; } = "localhost:9092";

    [Required]
    public string Topic { get; set; } = "crawl-jobs";

    /// <summary>How long to wait for Kafka when publishing or checking its health.</summary>
    [Range(1, 300)]
    public int RequestTimeoutSeconds { get; set; } = 5;
}
