using Crawler.Core;

namespace Crawler.Tests;

public class DomainLinkRatioTests
{
    private static DomainLinkRatio RatioOf(string html) =>
        DomainLinkRatio.Calculate(LinkExtractor.Extract(html, new Uri("https://example.com/")), "example.com");

    [Fact]
    public void Divides_internal_links_by_all_links()
    {
        var ratio = RatioOf("""<a href="/a"></a><a href="/b"></a><a href="/c"></a><a href="https://other.com"></a>""");

        Assert.Equal(new DomainLinkRatio(3, 4), ratio);
        Assert.Equal(0.75m, ratio.Value);
    }

    [Fact]
    public void Duplicate_and_ignored_links_do_not_change_the_ratio() =>
        Assert.Equal(0.5m, RatioOf(
            """<a href="/a"></a><a href="/a#x"></a><a href="mailto:a@b.com"></a><a href="https://other.com"></a>""").Value);

    [Fact]
    public void Www_is_a_different_host() =>
        Assert.Equal(0m, RatioOf("""<a href="https://www.example.com/"></a>""").Value);

    [Fact]
    public void Page_without_links_has_ratio_zero() =>
        Assert.Equal(0m, RatioOf("<p>no links</p>").Value);
}
