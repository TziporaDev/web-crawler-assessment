using Crawler.Core;
using Crawler.Core.Entities;
using Microsoft.Data.SqlClient;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Infrastructure.Persistence;

public class PageRepository(CrawlerDbContext db) : IPageRepository
{
    private const int MaxSaveAttempts = 3;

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

    public async Task EnsureStartPageAsync(Guid jobId, string normalizedUrl, CancellationToken cancellationToken)
    {
        if (!await db.Pages.AnyAsync(page => page.JobId == jobId, cancellationToken))
        {
            db.Pages.Add(new Page { JobId = jobId, NormalizedUrl = normalizedUrl, IsInternal = true });
            await db.SaveChangesAsync(cancellationToken);
            db.ChangeTracker.Clear();
        }
    }

    public async Task<List<Page>> SaveVisitAsync(
        Page page, IReadOnlyList<PageLink> links, CancellationToken cancellationToken)
    {
        for (var attempt = 1; ; attempt++)
        {
            try
            {
                return await SaveVisitOnceAsync(page, links, cancellationToken);
            }
            catch (DbUpdateException exception) when (IsDuplicateKey(exception) && attempt < MaxSaveAttempts)
            {
                // Another worker saved the same rows between our SELECT and INSERT.
                // Run again: now the SELECT finds them (DESIGN.md 5b).
            }
            finally
            {
                db.ChangeTracker.Clear();
            }
        }
    }

    public async Task<PageStatistics> GetStatisticsAsync(Guid jobId, CancellationToken cancellationToken)
    {
        // Only visited pages, so at most the page limit. One query instead of three.
        var visited = await db.Pages
            .Where(page => page.JobId == jobId && (page.IsCrawled || page.Error != null))
            .Select(page => new { page.IsCrawled, page.DomainLinkRatio })
            .ToListAsync(cancellationToken);
        var crawled = visited.Where(page => page.IsCrawled).ToList();
        return new PageStatistics(
            crawled.Count, visited.Count - crawled.Count, crawled.Average(page => page.DomainLinkRatio));
    }

    private async Task<List<Page>> SaveVisitOnceAsync(
        Page page, IReadOnlyList<PageLink> links, CancellationToken cancellationToken)
    {
        // Only the pages that this page links to (WHERE JobId = @j AND UrlHash IN (...), the unique index), not all
        // pages of the job: a job can have thousands. A link to the page itself is found too, because it is saved.
        var linkHashes = links.Select(link => Page.HashUrl(link.NormalizedUrl)).ToList();
        var saved = await db.Pages
            .Where(other => other.JobId == page.JobId && linkHashes.Contains(other.UrlHash))
            .Select(other => new { other.Id, other.UrlHash })
            .ToListAsync(cancellationToken);
        var idsByHash = saved.ToDictionary(other => Convert.ToHexString(other.UrlHash), other => other.Id);

        var savedChildren = await db.Edges
            .Where(edge => edge.JobId == page.JobId && edge.ParentPageId == page.Id)
            .Select(edge => edge.ChildPageId)
            .ToListAsync(cancellationToken);

        var newPages = new List<Page>();
        foreach (var link in links)
        {
            var edge = new Edge { JobId = page.JobId, ParentPageId = page.Id };
            if (idsByHash.TryGetValue(Convert.ToHexString(Page.HashUrl(link.NormalizedUrl)), out var childId))
            {
                if (savedChildren.Contains(childId)) // a list is enough: usually it is empty
                {
                    continue;
                }
                edge.ChildPageId = childId;
            }
            else
            {
                edge.ChildPage = new Page
                {
                    JobId = page.JobId,
                    NormalizedUrl = link.NormalizedUrl,
                    DiscoveredFromPageId = page.Id,
                    Depth = page.Depth + 1,
                    IsInternal = link.IsInternal
                };
                newPages.Add(edge.ChildPage);
            }
            db.Edges.Add(edge); // also adds its new child page
        }

        db.Pages.Update(page);
        await db.SaveChangesAsync(cancellationToken); // one SaveChanges = one transaction
        return newPages;
    }

    private static bool IsDuplicateKey(DbUpdateException exception) =>
        exception.InnerException is SqlException { Number: 2601 or 2627 };
}
