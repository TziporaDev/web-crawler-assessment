namespace Crawler.Core;

/// <summary>Turns a link into one canonical absolute URL, so equal pages have equal URLs.</summary>
public static class UrlNormalizer
{
    /// <returns>The normalized URL, or null when it is not a valid http(s) URL.</returns>
    public static Uri? Normalize(string url, Uri? baseUrl = null)
    {
        var isValid = baseUrl is null
            ? Uri.TryCreate(url, UriKind.Absolute, out var uri)
            : Uri.TryCreate(baseUrl, url, out uri);

        if (!isValid || (uri!.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps))
        {
            return null;
        }

        // Uri already lower-cases the host and hides default ports. The fragment is left out here.
        var schemeAndHost = uri.GetComponents(UriComponents.SchemeAndServer, UriFormat.UriEscaped);
        var path = uri.AbsolutePath.TrimEnd('/');
        return new Uri($"{schemeAndHost}{(path == "" ? "/" : path)}{uri.Query}");
    }
}
