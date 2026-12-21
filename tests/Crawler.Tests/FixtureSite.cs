using Crawler.Core;

namespace Crawler.Tests;

/// <summary>Serves tests/fixtures/site as https://site.test. A missing file is a 404.</summary>
public class FixtureSite : IPageFetcher
{
    public List<string> Requests { get; } = [];

    /// <summary>Throws like a crash of the worker, after this many requests.</summary>
    public int? CrashAfter { get; set; }

    /// <summary>Requested URL -> URL after the redirect.</summary>
    public Dictionary<string, string> Redirects { get; } = [];

    /// <summary>URL -> the exception to throw.</summary>
    public Dictionary<string, Exception> Errors { get; } = [];

    /// <summary>URL -> HTML, for pages that a test builds itself. It wins over the files.</summary>
    public Dictionary<string, string> Html { get; } = [];

    /// <summary>Runs on every request with its number (1 = the first), for example to move a test clock.</summary>
    public Action<int>? BeforeRequest { get; set; }

    public async Task<FetchedPage> FetchAsync(Uri url, string? allowedHost, CancellationToken cancellationToken)
    {
        if (Requests.Count == CrashAfter)
        {
            throw new InvalidOperationException("crash");
        }
        Requests.Add(url.AbsoluteUri);
        BeforeRequest?.Invoke(Requests.Count);

        if (Errors.TryGetValue(url.AbsoluteUri, out var error))
        {
            throw error;
        }
        var finalUrl = Redirects.TryGetValue(url.AbsoluteUri, out var target) ? new Uri(target) : url;

        if (Html.TryGetValue(finalUrl.AbsoluteUri, out var html))
        {
            return new FetchedPage(finalUrl, 200, html);
        }

        var name = finalUrl.AbsolutePath.Trim('/');
        var file = Path.Combine(AppContext.BaseDirectory, "fixtures", "site", $"{(name == "" ? "index" : name)}.html");
        if (!File.Exists(file))
        {
            throw new PermanentFetchException("returned 404", 404);
        }
        return new FetchedPage(finalUrl, 200, await File.ReadAllTextAsync(file, cancellationToken));
    }
}
