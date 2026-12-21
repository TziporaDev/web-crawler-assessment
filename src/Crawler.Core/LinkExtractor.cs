using AngleSharp.Html.Parser;

namespace Crawler.Core;

public static class LinkExtractor
{
    /// <summary>Returns the unique, normalized http(s) links of a page, in page order.</summary>
    /// <param name="pageUrl">
    /// The final URL of the response (after redirects), NOT the normalized one:
    /// "post-1" on /blog/ is /blog/post-1, but on /blog it is /post-1.
    /// </param>
    public static IReadOnlyList<Uri> Extract(string html, Uri pageUrl)
    {
        var document = new HtmlParser().ParseDocument(html);

        // <base href> changes how relative links are resolved.
        var baseHref = document.QuerySelector("base[href]")?.GetAttribute("href");
        var baseUrl = baseHref is not null && Uri.TryCreate(pageUrl, baseHref, out var custom)
            ? custom
            : pageUrl;

        return document.QuerySelectorAll("a[href]")
            .Select(link => UrlNormalizer.Normalize(link.GetAttribute("href")!, baseUrl))
            .OfType<Uri>() // drops the nulls: mailto:, tel:, javascript:, invalid
            .DistinctBy(link => link.AbsoluteUri)
            .ToList();
    }
}
