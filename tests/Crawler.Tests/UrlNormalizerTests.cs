using Crawler.Core;

namespace Crawler.Tests;

public class UrlNormalizerTests
{
    private static readonly Uri Page = new("https://example.com/docs/guide/intro");

    [Theory]
    [InlineData("/about", "https://example.com/about")]
    [InlineData("../b", "https://example.com/docs/b")]
    [InlineData("c", "https://example.com/docs/guide/c")]
    [InlineData("?page=2", "https://example.com/docs/guide/intro?page=2")]
    [InlineData("//other.com/x", "https://other.com/x")]
    [InlineData("#team", "https://example.com/docs/guide/intro")]
    public void Resolves_relative_links(string link, string expected) =>
        Assert.Equal(expected, UrlNormalizer.Normalize(link, Page)?.AbsoluteUri);

    [Theory]
    [InlineData("https://example.com/about#team", "https://example.com/about")]
    [InlineData("https://example.com/about/", "https://example.com/about")]
    [InlineData("https://example.com", "https://example.com/")]
    [InlineData("https://Example.COM/About", "https://example.com/About")]
    [InlineData("https://example.com:443/a", "https://example.com/a")]
    [InlineData("http://example.com:80/a", "http://example.com/a")]
    [InlineData("http://example.com:8080/a", "http://example.com:8080/a")]
    [InlineData("https://example.com/a/?q=1#x", "https://example.com/a?q=1")]
    public void Normalizes_absolute_urls(string url, string expected) =>
        Assert.Equal(expected, UrlNormalizer.Normalize(url)?.AbsoluteUri);

    [Theory]
    [InlineData("mailto:a@example.com")]
    [InlineData("tel:123")]
    [InlineData("javascript:void(0)")]
    [InlineData("ftp://example.com/file")]
    [InlineData("http://")]
    public void Rejects_non_http_links(string link) =>
        Assert.Null(UrlNormalizer.Normalize(link, Page));

    [Theory]
    [InlineData("")]
    [InlineData("example.com")]
    [InlineData("/about")]
    public void Rejects_a_start_url_that_is_not_absolute(string url) =>
        Assert.Null(UrlNormalizer.Normalize(url));

    // The table in docs/DESIGN.md, section 7c.
    [Theory]
    [InlineData("/about", "https://example.com/about")]
    [InlineData("post-1", "https://example.com/blog/post-1")]
    [InlineData("../contact", "https://example.com/contact")]
    [InlineData("/about#team", "https://example.com/about")]
    [InlineData("HTTPS://Example.COM/About/", "https://example.com/About")]
    [InlineData("https://example.com:443/", "https://example.com/")]
    [InlineData("mailto:a@example.com", null)]
    [InlineData("tel:123", null)]
    [InlineData("javascript:void(0)", null)]
    public void Follows_the_design_table(string link, string? expected) =>
        Assert.Equal(expected, UrlNormalizer.Normalize(link, new Uri("https://example.com/blog/"))?.AbsoluteUri);
}
