using Crawler.Api.Services;
using Crawler.Core.Entities;

namespace Crawler.Tests;

public class TreeBuilderTests
{
    private static Page NewPage(long id, string url, long? parent, decimal? ratio, bool isInternal = true) => new()
    {
        Id = id, NormalizedUrl = url, DiscoveredFromPageId = parent, DomainLinkRatio = ratio,
        IsInternal = isInternal, IsCrawled = isInternal
    };

    private static Edge Link(long parent, long child) => new() { ParentPageId = parent, ChildPageId = child };

    // The worked example in docs/DESIGN.md, section 2b.
    [Fact]
    public void Builds_the_design_example_with_a_cycle()
    {
        var root = TreeBuilder.Build(
            [
                NewPage(1, "https://example.com/", null, 0.67m),
                NewPage(2, "https://example.com/about", 1, 1m),
                NewPage(3, "https://example.com/blog", 1, 0m),
                NewPage(4, "https://google.com/", 1, null, isInternal: false)
            ],
            [Link(1, 2), Link(1, 3), Link(1, 4), Link(2, 1)])!;

        Assert.Equal(("https://example.com/", 0.67m), (root.Url, root.Ratio));
        Assert.Equal(
            ["https://example.com/about", "https://example.com/blog", "https://google.com/"],
            root.Children.Select(child => child.Url));

        var about = root.Children[0];
        Assert.Equal(["https://example.com/"], about.OutgoingLinks); // the link back is listed...
        Assert.Empty(about.Children);                                // ...but not followed again

        var google = root.Children[2];
        Assert.Equal((false, false, null), (google.IsInternal, google.IsCrawled, google.Ratio));
    }

    [Fact]
    public void Page_linked_from_two_pages_is_one_child_and_two_outgoing_links()
    {
        var root = TreeBuilder.Build(
            [NewPage(1, "a", null, 1m), NewPage(2, "b", 1, 1m), NewPage(3, "c", 1, 1m), NewPage(4, "d", 2, 1m)],
            [Link(1, 2), Link(1, 3), Link(2, 4), Link(3, 4)])!;

        var (b, c) = (root.Children[0], root.Children[1]);
        Assert.Equal("d", Assert.Single(b.Children).Url);
        Assert.Empty(c.Children);
        Assert.Equal(["d"], b.OutgoingLinks);
        Assert.Equal(["d"], c.OutgoingLinks);
    }

    [Fact]
    public void No_pages_yet_gives_no_tree() => Assert.Null(TreeBuilder.Build([], []));

    [Fact]
    public void Children_are_ordered_by_page_id()
    {
        var root = TreeBuilder.Build(
            [NewPage(4, "d", 1, 1m), NewPage(2, "b", 1, 1m), NewPage(1, "a", null, 1m), NewPage(3, "c", 1, 1m)], [])!;

        Assert.Equal(["b", "c", "d"], root.Children.Select(child => child.Url));
    }
}
