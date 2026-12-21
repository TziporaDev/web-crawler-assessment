namespace Crawler.Core.Entities;

public class Job : AuditableEntity
{
    public Guid Id { get; set; }
    public required string Url { get; set; }

    /// <summary>Links to this host are internal. Changes when the start page redirects to another host.</summary>
    public required string StartHost { get; set; }
    public int MaxDepth { get; set; }
    public JobStatus Status { get; set; } = JobStatus.Pending;
    public DateTime? StartedAt { get; set; }
    public DateTime? CompletedAt { get; set; }
    public string? FailureReason { get; set; }
    public int PagesCrawled { get; set; }
    public int PagesFailed { get; set; }

    /// <summary>The crawl stopped at the page limit, so some pages were not crawled.</summary>
    public bool LimitReached { get; set; }

    /// <summary>Calculated once, when the job finishes. Null when no page was crawled.</summary>
    public decimal? AverageRatio { get; set; }

    /// <summary>How many times a worker claimed this job.</summary>
    public int Attempts { get; set; }

    /// <summary>The worker that owns this job, until <see cref="LeaseUntil"/> (DESIGN.md 5b).</summary>
    public string? LeaseOwner { get; set; }
    public DateTime? LeaseUntil { get; set; }
}
