namespace Crawler.Core.Entities;

/// <summary>A Kafka message saved in the same transaction as the job (DESIGN.md 4b).</summary>
public class OutboxMessage : AuditableEntity
{
    public long Id { get; set; }
    public Guid MessageId { get; set; }
    public Guid JobId { get; set; }
    public required string Topic { get; set; }
    public required string Payload { get; set; }

    /// <summary>Null until the message is published.</summary>
    public DateTime? SentAt { get; set; }
    public int Attempts { get; set; }
    public string? LastError { get; set; }
}
