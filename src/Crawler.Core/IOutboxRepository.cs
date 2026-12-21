using Crawler.Core.Entities;

namespace Crawler.Core;

public interface IOutboxRepository
{
    /// <summary>The oldest unsent messages. Changes to them are saved by <see cref="SaveChangesAsync"/>.</summary>
    Task<List<OutboxMessage>> GetUnsentAsync(int maxCount, CancellationToken cancellationToken);

    Task<int> CountUnsentAsync(CancellationToken cancellationToken);

    Task SaveChangesAsync(CancellationToken cancellationToken);
}
