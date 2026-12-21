using Crawler.Core;
using Crawler.Core.Options;

namespace Crawler.Tests;

public class CrawlRequestValidatorTests
{
    private static readonly CrawlerOptions Options = new() { DefaultMaxDepth = 2, MaxAllowedDepth = 5 };

    private static (Uri Url, int MaxDepth) Validate(string? url, int? maxDepth = null) =>
        CrawlRequestValidator.Validate(url, maxDepth, Options);

    [Fact]
    public void Uses_the_default_depth_when_the_request_has_none() =>
        Assert.Equal((new Uri("https://example.com/"), 2), Validate("https://example.com"));

    [Theory]
    [InlineData(0)]
    [InlineData(5)]
    public void Accepts_the_depth_limits(int maxDepth) =>
        Assert.Equal(maxDepth, Validate("https://example.com", maxDepth).MaxDepth);

    [Theory]
    [InlineData(-1)]
    [InlineData(6)]
    public void Rejects_a_depth_outside_the_limits(int maxDepth) =>
        Assert.Throws<InvalidCrawlRequestException>(() => Validate("https://example.com", maxDepth));

    [Theory]
    [InlineData(null)]
    [InlineData(" ")]
    [InlineData("example.com")]
    [InlineData("/about")]
    [InlineData("ftp://example.com")]
    [InlineData("mailto:a@example.com")]
    public void Rejects_a_url_that_is_not_absolute_http(string? url) =>
        Assert.Throws<InvalidCrawlRequestException>(() => Validate(url));

    [Theory]
    [InlineData("http://localhost:8080")]
    [InlineData("http://LOCALHOST./")]
    [InlineData("http://api.localhost")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://127.1")]        // short form of 127.0.0.1
    [InlineData("http://2130706433")]   // 127.0.0.1 as one number
    [InlineData("http://0x7f000001")]   // 127.0.0.1 in hex
    [InlineData("http://0.0.0.0")]
    [InlineData("http://10.1.2.3")]
    [InlineData("http://172.16.0.1")]
    [InlineData("http://172.31.255.255")]
    [InlineData("http://192.168.1.1")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://[::1]")]
    [InlineData("http://[::ffff:10.0.0.1]")]
    [InlineData("http://[fd00::1]")]
    [InlineData("http://[fe80::1]")]
    public void Rejects_internal_addresses(string url) =>
        Assert.Throws<InvalidCrawlRequestException>(() => Validate(url));

    [Theory]
    [InlineData("http://8.8.8.8")]
    [InlineData("http://172.15.0.1")]
    [InlineData("http://172.32.0.1")]
    [InlineData("http://localhost.example.com")]
    [InlineData("http://[2001:4860:4860::8888]")]
    public void Accepts_public_addresses(string url) => Validate(url);

    [Fact]
    public void Rejects_a_url_longer_than_the_limit()
    {
        var longest = "https://example.com/".PadRight(2048, 'a');

        Validate(longest);
        Assert.Throws<InvalidCrawlRequestException>(() => Validate(longest + "a"));
    }

    [Fact]
    public void Rejects_a_url_that_is_too_long_after_normalization()
    {
        // 400 characters, but each "e with accent" becomes 6 characters when it is percent-encoded.
        var url = "https://example.com/" + new string((char)0xE9, 400);

        Assert.True(url.Length < 2048);
        var error = Assert.Throws<InvalidCrawlRequestException>(() => Validate(url));
        Assert.Contains("after normalization", error.Message);
    }
}
