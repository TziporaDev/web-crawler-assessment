using Crawler.Core;
using Crawler.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public class JobRepository(CrawlerDbContext db, TimeProvider clock) : IJobRepository
{
    public async Task AddAsync(Job job, OutboxMessage message, CancellationToken cancellationToken)
    {
        db.Jobs.Add(job);
        db.OutboxMessages.Add(message);
        await db.SaveChangesAsync(cancellationToken); // one SaveChanges = one transaction
    }

    public Task<Job?> FindAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.Jobs.AsNoTracking().SingleOrDefaultAsync(job => job.Id == jobId, cancellationToken);

    public Task<List<Job>> GetHistoryAsync(int skip, int take, CancellationToken cancellationToken) =>
        db.Jobs.AsNoTracking()
            .OrderByDescending(job => job.CreatedAt)
            .ThenBy(job => job.Id) // jobs created at the same moment keep a fixed order between pages
            .Skip(skip)
            .Take(take)
            .ToListAsync(cancellationToken);

    public Task<int> CountAsync(CancellationToken cancellationToken) => db.Jobs.CountAsync(cancellationToken);

    // ExecuteUpdate = one UPDATE statement, so checking and changing the job is atomic.
    // It skips the audit interceptor: every update must set UpdatedAt.

    public async Task<ClaimResult> TryClaimAsync(
        Guid jobId, string owner, TimeSpan lease, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var leaseUntil = now + lease;
        var updated = await db.Jobs
            .Where(job => job.Id == jobId
                && (job.Status == JobStatus.Pending
                    || (job.Status == JobStatus.Running && job.LeaseUntil < now)))
            .ExecuteUpdateAsync(set => set
                .SetProperty(job => job.Status, JobStatus.Running)
                .SetProperty(job => job.LeaseOwner, owner)
                .SetProperty(job => job.LeaseUntil, leaseUntil)
                .SetProperty(job => job.StartedAt, job => job.StartedAt ?? now)
                .SetProperty(job => job.Attempts, job => job.Attempts + 1)
                .SetProperty(job => job.UpdatedAt, now), cancellationToken);

        var job = await FindAsync(jobId, cancellationToken);
        var status = job switch
        {
            null => ClaimStatus.NotFound,
            _ when updated == 1 => ClaimStatus.Claimed,
            { Status: JobStatus.Pending or JobStatus.Running } => ClaimStatus.Busy,
            _ => ClaimStatus.Finished
        };
        return new ClaimResult(status, job);
    }

    public async Task<bool> RenewLeaseAsync(
        Guid jobId, string owner, TimeSpan lease, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var leaseUntil = now + lease;
        return await Owned(jobId, owner).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.LeaseUntil, leaseUntil)
            .SetProperty(job => job.UpdatedAt, now), cancellationToken) == 1;
    }

    public async Task<bool> ReleaseAsync(
        Guid jobId, string owner, bool refundAttempt, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var expired = now.AddSeconds(-1);
        var refund = refundAttempt ? 1 : 0;
        return await Owned(jobId, owner).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.LeaseUntil, expired)
            .SetProperty(job => job.Attempts, job => job.Attempts - refund)
            .SetProperty(job => job.UpdatedAt, now), cancellationToken) == 1;
    }

    public async Task<bool> SetStartHostAsync(
        Guid jobId, string owner, string startHost, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        return await Owned(jobId, owner).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.StartHost, startHost)
            .SetProperty(job => job.UpdatedAt, now), cancellationToken) == 1;
    }

    public async Task<bool> UpdateProgressAsync(
        Guid jobId, string owner, int pagesCrawled, int pagesFailed, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        return await Owned(jobId, owner).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.PagesCrawled, pagesCrawled)
            .SetProperty(job => job.PagesFailed, pagesFailed)
            .SetProperty(job => job.UpdatedAt, now), cancellationToken) == 1;
    }

    public async Task<bool> FinishAsync(
        Guid jobId, string owner, JobResult result, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var failureReason = ColumnLimits.Truncate(result.FailureReason); // ExecuteUpdate skips the entity setters
        return await Owned(jobId, owner).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.Status, result.Status)
            .SetProperty(job => job.FailureReason, failureReason)
            .SetProperty(job => job.PagesCrawled, result.Statistics.Crawled)
            .SetProperty(job => job.PagesFailed, result.Statistics.Failed)
            .SetProperty(job => job.AverageRatio, result.Statistics.AverageRatio)
            .SetProperty(job => job.LimitReached, result.LimitReached)
            .SetProperty(job => job.CompletedAt, now)
            .SetProperty(job => job.LeaseOwner, (string?)null)
            .SetProperty(job => job.LeaseUntil, (DateTime?)null)
            .SetProperty(job => job.UpdatedAt, now), cancellationToken) == 1;
    }

    public async Task FailPendingAsync(Guid jobId, string reason, CancellationToken cancellationToken)
    {
        var now = UtcNow();
        var failureReason = ColumnLimits.Truncate(reason);
        await db.Jobs
            .Where(job => job.Id == jobId && job.Status == JobStatus.Pending)
            .ExecuteUpdateAsync(set => set
                .SetProperty(job => job.Status, JobStatus.Failed)
                .SetProperty(job => job.FailureReason, failureReason)
                .SetProperty(job => job.CompletedAt, now)
                .SetProperty(job => job.UpdatedAt, now), cancellationToken);
    }

    private IQueryable<Job> Owned(Guid jobId, string owner) => db.Jobs.Where(
        job => job.Id == jobId && job.Status == JobStatus.Running && job.LeaseOwner == owner);

    private DateTime UtcNow() => clock.GetUtcNow().UtcDateTime;
}
