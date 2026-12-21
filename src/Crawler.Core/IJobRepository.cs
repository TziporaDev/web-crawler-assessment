using Crawler.Core.Entities;

namespace Crawler.Core;

public enum ClaimStatus
{
    /// <summary>This worker owns the job now.</summary>
    Claimed,

    /// <summary>Another worker owns it until Job.LeaseUntil.</summary>
    Busy,
    Finished,
    NotFound
}

public record ClaimResult(ClaimStatus Status, Job? Job);

public record JobResult(JobStatus Status, string? FailureReason, PageStatistics Statistics, bool LimitReached = false);

public interface IJobRepository
{
    /// <summary>Saves both rows in one transaction, or neither (transactional outbox).</summary>
    Task AddAsync(Job job, OutboxMessage message, CancellationToken cancellationToken);

    Task<Job?> FindAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>Most recent first.</summary>
    Task<List<Job>> GetHistoryAsync(int skip, int take, CancellationToken cancellationToken);

    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>Takes the job if it is pending, or if its worker died (DESIGN.md 5b).</summary>
    Task<ClaimResult> TryClaimAsync(Guid jobId, string owner, TimeSpan lease, CancellationToken cancellationToken);

    // The methods below change the job only while the owner still has it, and return false when it does not.

    Task<bool> RenewLeaseAsync(Guid jobId, string owner, TimeSpan lease, CancellationToken cancellationToken);

    /// <summary>Lets any worker claim the job now.</summary>
    /// <param name="refundAttempt">True when the job did nothing wrong, for example on shutdown.</param>
    Task<bool> ReleaseAsync(Guid jobId, string owner, bool refundAttempt, CancellationToken cancellationToken);

    Task<bool> SetStartHostAsync(Guid jobId, string owner, string startHost, CancellationToken cancellationToken);

    Task<bool> UpdateProgressAsync(
        Guid jobId, string owner, int pagesCrawled, int pagesFailed, CancellationToken cancellationToken);

    /// <summary>Saves the final status and the statistics.</summary>
    Task<bool> FinishAsync(Guid jobId, string owner, JobResult result, CancellationToken cancellationToken);

    /// <summary>For a poison message: nobody can process this job. Changes only a pending job.</summary>
    Task FailPendingAsync(Guid jobId, string reason, CancellationToken cancellationToken);
}
