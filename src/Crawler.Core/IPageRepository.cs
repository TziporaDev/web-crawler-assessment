using Crawler.Core.Entities;

namespace Crawler.Core;

public record PageLink(string NormalizedUrl, bool IsInternal);

public record PageStatistics(int Crawled, int Failed, decimal? AverageRatio);

public interface IPageRepository
{
    Task<List<Page>> GetPagesAsync(Guid jobId, CancellationToken cancellationToken);

    Task<List<Edge>> GetEdgesAsync(Guid jobId, CancellationToken cancellationToken);

    /// <summary>Saves the start page, or does nothing when the job runs again.</summary>
    Task EnsureStartPageAsync(Guid jobId, string normalizedUrl, CancellationToken cancellationToken);

    /// <summary>
    /// Saves a visited page, its new child pages and its edges, all or nothing.
    /// Safe to repeat: rows that already exist are skipped.
    /// </summary>
    /// <returns>Only the pages that this page discovered.</returns>
    Task<List<Page>> SaveVisitAsync(Page page, IReadOnlyList<PageLink> links, CancellationToken cancellationToken);

    Task<PageStatistics> GetStatisticsAsync(Guid jobId, CancellationToken cancellationToken);
}
