using Crawler.Api.Models;
using Crawler.Core.Entities;

namespace Crawler.Api.Services;

public static class TreeBuilder
{
    /// <summary>
    /// Children come from DiscoveredFromPageId (one parent per page), so links in a circle cannot
    /// create an endless tree. OutgoingLinks come from the edges, so they show every link.
    /// </summary>
    /// <returns>The start page, or null when no page is saved yet.</returns>
    public static TreeNode? Build(IReadOnlyList<Page> pages, IReadOnlyList<Edge> edges)
    {
        var urls = pages.ToDictionary(page => page.Id, page => page.NormalizedUrl);
        var linksByPage = edges.ToLookup(edge => edge.ParentPageId, edge => urls[edge.ChildPageId]);
        var nodes = pages.ToDictionary(page => page.Id, page => new TreeNode(
            page.NormalizedUrl, page.DomainLinkRatio, page.IsInternal, page.IsCrawled, page.HttpStatus, page.Error,
            linksByPage[page.Id].ToList(), []));

        TreeNode? root = null;
        foreach (var page in pages.OrderBy(page => page.Id)) // the same order of children on every refresh
        {
            if (page.DiscoveredFromPageId is { } parentId)
            {
                nodes[parentId].Children.Add(nodes[page.Id]);
            }
            else
            {
                root = nodes[page.Id];
            }
        }
        return root;
    }
}
