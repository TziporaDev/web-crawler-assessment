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

    public async Task<FetchedPage> FetchAsync(Uri url, string? allowedHost, CancellationToken cancellationToken)
    {
        if (Requests.Count == CrashAfter)
        {
            throw new InvalidOperationException("crash");
        }
        Requests.Add(url.AbsoluteUri);

        if (Errors.TryGetValue(url.AbsoluteUri, out var error))
        {
            throw error;
        }
        var finalUrl = Redirects.TryGetValue(url.AbsoluteUri, out var target) ? new Uri(target) : url;

        var name = finalUrl.AbsolutePath.Trim('/');
        var file = Path.Combine(AppContext.BaseDirectory, "fixtures", "site", $"{(name == "" ? "index" : name)}.html");
        if (!File.Exists(file))
        {
            throw new PermanentFetchException("returned 404", 404);
        }
        return new FetchedPage(finalUrl, 200, await File.ReadAllTextAsync(file, cancellationToken));
    }
}
