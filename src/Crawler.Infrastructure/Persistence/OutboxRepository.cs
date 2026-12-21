using Crawler.Core;
using Crawler.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public class OutboxRepository(CrawlerDbContext db) : IOutboxRepository
{
    public Task<List<OutboxMessage>> GetUnsentAsync(int maxCount, CancellationToken cancellationToken) =>
        db.OutboxMessages
            .Where(message => message.SentAt == null)
            .OrderBy(message => message.CreatedAt)
            .Take(maxCount)
            .ToListAsync(cancellationToken);

    public Task<int> CountUnsentAsync(CancellationToken cancellationToken) =>
        db.OutboxMessages.CountAsync(message => message.SentAt == null, cancellationToken);

    public Task SaveChangesAsync(CancellationToken cancellationToken) => db.SaveChangesAsync(cancellationToken);
}
