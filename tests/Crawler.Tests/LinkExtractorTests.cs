using Crawler.Core;

namespace Crawler.Tests;

public class LinkExtractorTests
{
    private static readonly Uri Page = new("https://example.com/");

    private static string[] Extract(string html) =>
        LinkExtractor.Extract(html, Page).Select(link => link.AbsoluteUri).ToArray();

    [Fact]
    public void Same_link_twice_on_a_page_is_returned_once() =>
        Assert.Equal(
            ["https://example.com/about"],
            Extract("""<a href="/about">1</a><a href="/about#team">2</a><a href="https://EXAMPLE.com/about/">3</a>"""));

    [Fact]
    public void Different_queries_and_path_case_are_different_links() =>
        Assert.Equal(3, Extract("""<a href="/a?p=1"></a><a href="/a?p=2"></a><a href="/A?p=1"></a>""").Length);

    [Fact]
    public void Ignores_non_http_links_and_anchors_without_href() =>
        Assert.Empty(Extract("""<a href="mailto:a@b.com"></a><a href="tel:1"></a><a href="javascript:x()"></a><a name="x"></a>"""));

    [Fact]
    public void Uses_the_base_element_for_relative_links() =>
        Assert.Equal(["https://example.com/docs/a"], Extract("""<base href="/docs/"><a href="a"></a>"""));
}
