namespace Crawler.Core.Entities;

public class Job : AuditableEntity
{
    public Guid Id { get; set; }
    public required string Url { get; set; }
    public required string StartHost { get; set; }
    public int MaxDepth { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? FailureReason { get; set; }
    public int PagesCrawled { get; set; }
    public int PagesFailed { get; set; }

    /// <summary>The worker that owns this job, until <see cref="LeaseUntil"/> (DESIGN.md 5b).</summary>
    public string? LeaseOwner { get; set; }
    public DateTime? LeaseUntil { get; set; }
}
