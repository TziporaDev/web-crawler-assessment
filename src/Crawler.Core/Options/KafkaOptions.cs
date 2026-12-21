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

    [Required]
    public string DlqTopic { get; set; } = "crawl-jobs-dlq";

    /// <summary>Partitions of the crawl-jobs topic: the most workers that can run at the same time.</summary>
    [Range(1, 1000)]
    public int Partitions { get; set; } = 3;

    [Required]
    public string ConsumerGroup { get; set; } = "crawl-worker";

    /// <summary>After this many failed attempts the message goes to the DLQ.</summary>
    [Range(1, 100)]
    public int MaxProcessingAttempts { get; set; } = 3;

    /// <summary>The wait before the worker tries a failed message again.</summary>
    [Range(0, 3600)]
    public int RetryDelaySeconds { get; set; } = 5;

    /// <summary>How long to wait for Kafka when publishing or checking its health.</summary>
    [Range(1, 300)]
    public int RequestTimeoutSeconds { get; set; } = 5;
}
