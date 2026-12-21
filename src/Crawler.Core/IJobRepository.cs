using Crawler.Core.Entities;

namespace Crawler.Core;

public interface IJobRepository
{
    /// <summary>Saves both rows in one transaction, or neither (transactional outbox).</summary>
    Task AddAsync(Job job, OutboxMessage message, CancellationToken cancellationToken);

    Task<Job?> FindAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>Most recent first.</summary>
    Task<List<Job>> GetHistoryAsync(int skip, int take, CancellationToken cancellationToken);

    Task<int> CountAsync(CancellationToken cancellationToken);

    /// <summary>Average Domain Link Ratio of the crawled pages, or null when there are none.</summary>
    Task<decimal?> GetAverageRatioAsync(Guid jobId, CancellationToken cancellationToken);
}
