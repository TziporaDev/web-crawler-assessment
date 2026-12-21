using System.ComponentModel.DataAnnotations;

namespace Crawler.Core.Options;

/// <summary>The "Kafka" section of appsettings.json (DESIGN.md 6e).</summary>
public class KafkaOptions
{
    public const string Section = "Kafka";

    [Required]
    public string Topic { get; set; } = "crawl-jobs";
}
