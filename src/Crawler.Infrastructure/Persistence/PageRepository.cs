using Crawler.Core;
using Crawler.Core.Entities;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public class PageRepository(CrawlerDbContext db) : IPageRepository
{
    public Task<List<Page>> GetPagesAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.Pages.AsNoTracking()
            .Where(page => page.JobId == jobId)
            .OrderBy(page => page.Id)
            .ToListAsync(cancellationToken);

    public Task<List<Edge>> GetEdgesAsync(Guid jobId, CancellationToken cancellationToken) =>
        db.Edges.AsNoTracking()
            .Where(edge => edge.JobId == jobId)
            .OrderBy(edge => edge.ParentPageId).ThenBy(edge => edge.ChildPageId)
            .ToListAsync(cancellationToken);
}
