namespace Crawler.Core;

/// <param name="FinalUrl">The URL after redirects. Relative links are resolved against it.</param>
public record FetchedPage(Uri FinalUrl, int StatusCode, string Html);

public interface IPageFetcher
{
    /// <summary>
    /// Downloads one HTML page. The exception messages continue the word "Page", for example "returned 404".
    /// </summary>
    /// <param name="allowedHost">Redirects to another host are errors. Null allows every public host.</param>
    /// <exception cref="TransientFetchException">Still failing after all the retries.</exception>
    /// <exception cref="PermanentFetchException">Retrying does not help.</exception>
    Task<FetchedPage> FetchAsync(Uri url, string? allowedHost, CancellationToken cancellationToken);
}
