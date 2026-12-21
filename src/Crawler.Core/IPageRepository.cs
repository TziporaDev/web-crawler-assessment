using Crawler.Core.Entities;

namespace Crawler.Core;

public interface IPageRepository
{
    Task<List<Page>> GetPagesAsync(Guid jobId, CancellationToken cancellationToken);

    Task<List<Edge>> GetEdgesAsync(Guid jobId, CancellationToken cancellationToken);
}
