using Crawler.Core;
using Crawler.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public class JobRepository(CrawlerDbContext db) : IJobRepository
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

    public Task<decimal?> GetAverageRatioAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.Pages
            .Where(page => page.JobId == jobId && page.IsCrawled)
            .AverageAsync(page => page.DomainLinkRatio, cancellationToken);
}
