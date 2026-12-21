namespace Crawler.Core;

/// <summary>Internal links (same host as the job URL) divided by all outgoing links.</summary>
public record DomainLinkRatio(int InternalLinks, int TotalLinks)
{
    public decimal Value => TotalLinks == 0 ? 0m : (decimal)InternalLinks / TotalLinks;

    /// <param name="links">Unique links, as returned by <see cref="LinkExtractor"/>.</param>
    public static DomainLinkRatio Calculate(IReadOnlyCollection<Uri> links, string startHost) =>
        new(links.Count(link => IsInternal(link, startHost)), links.Count);

    public static bool IsInternal(Uri link, string startHost) =>
        string.Equals(link.Host, startHost, StringComparison.OrdinalIgnoreCase);
}
