using System.Net;
using System.Text;
using Crawler.Core;
using Crawler.Core.Options;
using Crawler.Infrastructure.Http;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crawler.Tests;

public class HttpPageFetcherTests
{
    /// <summary>Answers from a list, one response per request.</summary>
    private class FakeServer(params Func<HttpResponseMessage>[] responses) : HttpMessageHandler
    {
        public List<string> Requests { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            await Task.Yield();
            Requests.Add(request.RequestUri!.AbsoluteUri);
            return responses[Math.Min(Requests.Count, responses.Length) - 1]();
        }
    }

    private static readonly Uri Url = new("https://site.test/a");

    private static HttpResponseMessage Html(string html = "<p>ok</p>") =>
        new(HttpStatusCode.OK) { Content = new StringContent(html, Encoding.UTF8, "text/html") };

    private static HttpResponseMessage Status(HttpStatusCode status) => new(status);

    private static HttpResponseMessage Redirect(string location) =>
        new(HttpStatusCode.Found) { Headers = { Location = new Uri(location, UriKind.RelativeOrAbsolute) } };

    private static Task<FetchedPage> Fetch(HttpMessageHandler server, string? allowedHost = "site.test", Uri? url = null) =>
        new HttpPageFetcher(
            new HttpClient(server),
            Microsoft.Extensions.Options.Options.Create(new CrawlerOptions
            {
                HttpRetryCount = 3, HttpRetryBaseDelayMs = 0, MaxRedirects = 2, MaxPageSizeBytes = 100
            }),
            NullLogger<HttpPageFetcher>.Instance).FetchAsync(url ?? Url, allowedHost, CancellationToken.None);

    [Theory]
    [InlineData(HttpStatusCode.ServiceUnavailable)]
    [InlineData(HttpStatusCode.TooManyRequests)]
    public async Task Retries_transient_errors(HttpStatusCode status)
    {
        var server = new FakeServer(() => Status(status), () => throw new HttpRequestException("reset"), () => Html());

        Assert.Equal("<p>ok</p>", (await Fetch(server)).Html);
        Assert.Equal(3, server.Requests.Count);
    }

    [Fact]
    public async Task Gives_up_after_the_retries()
    {
        var server = new FakeServer(() => Status(HttpStatusCode.InternalServerError));

        var error = await Assert.ThrowsAsync<TransientFetchException>(() => Fetch(server));
        Assert.Equal(("returned 500", 500), (error.Message, error.StatusCode));
        Assert.Equal(4, server.Requests.Count); // the first attempt + 3 retries
    }

    [Theory]
    [InlineData(HttpStatusCode.NotFound)]
    [InlineData(HttpStatusCode.Forbidden)]
    public async Task Does_not_retry_permanent_errors(HttpStatusCode status)
    {
        var server = new FakeServer(() => Status(status));

        var error = await Assert.ThrowsAsync<PermanentFetchException>(() => Fetch(server));
        Assert.Equal((int)status, error.StatusCode);
        Assert.Single(server.Requests);
    }

    [Fact]
    public async Task Follows_a_redirect_and_returns_the_final_url()
    {
        var page = await Fetch(new FakeServer(() => Redirect("/a/"), () => Html()));

        Assert.Equal("https://site.test/a/", page.FinalUrl.AbsoluteUri);
    }

    [Fact]
    public async Task Redirect_to_another_host_is_allowed_only_without_an_allowed_host()
    {
        static FakeServer Server() => new(() => Redirect("https://other.test/"), () => Html());

        await Assert.ThrowsAsync<PermanentFetchException>(() => Fetch(Server()));
        Assert.Equal("other.test", (await Fetch(Server(), allowedHost: null)).FinalUrl.Host);
    }

    [Theory]
    [InlineData("/a")]            // endless loop
    [InlineData("ftp://site.test/")]
    public Task Rejects_bad_redirects(string location) =>
        Assert.ThrowsAsync<PermanentFetchException>(() => Fetch(new FakeServer(() => Redirect(location))));

    [Theory]
    [InlineData("application/pdf", false)]
    [InlineData("application/xhtml+xml", true)]
    public async Task Accepts_only_html(string contentType, bool isHtml)
    {
        var server = new FakeServer(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new StringContent("x", Encoding.UTF8, contentType)
        });

        if (isHtml)
        {
            Assert.Equal("x", (await Fetch(server)).Html);
        }
        else
        {
            await Assert.ThrowsAsync<NotHtmlException>(() => Fetch(server));
        }
    }

    [Fact]
    public async Task Rejects_a_page_that_is_too_large()
    {
        var error = await Assert.ThrowsAsync<PermanentFetchException>(
            () => Fetch(new FakeServer(() => Html(new string('x', 101)))));
        Assert.Contains("larger than 100 bytes", error.Message);
    }

    // The real connection code: "localhost" is resolved to 127.0.0.1, which must be blocked before connecting.
    [Theory]
    [InlineData("http://localhost:1/")]
    [InlineData("http://127.0.0.1:1/")]
    public async Task Blocks_a_host_that_resolves_to_a_private_address(string url)
    {
        var error = await Assert.ThrowsAsync<PermanentFetchException>(
            () => Fetch(PageFetcherExtensions.CreateHandler(), null, new Uri(url)));
        Assert.Contains("private network", error.Message);
    }

    [Fact]
    public async Task Blocks_a_redirect_to_a_private_address()
    {
        // The first answer is fake; the redirect goes through the real connection code.
        var server = new RedirectThenConnect();
        var error = await Assert.ThrowsAsync<PermanentFetchException>(() => Fetch(server, allowedHost: null));
        Assert.Contains("private network", error.Message);
    }

    private class RedirectThenConnect() : DelegatingHandler(PageFetcherExtensions.CreateHandler())
    {
        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken) =>
            request.RequestUri == Url
                ? Task.FromResult(Redirect("http://localhost:1/"))
                : base.SendAsync(request, cancellationToken);
    }

    /// <summary>The first requests wait until the client gives up (a server that does not answer).</summary>
    private class HangingServer(int hangingRequests) : HttpMessageHandler
    {
        public int Requests { get; private set; }

        protected override async Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request, CancellationToken cancellationToken)
        {
            if (++Requests <= hangingRequests)
            {
                await Task.Delay(Timeout.Infinite, cancellationToken);
            }
            return Html();
        }
    }

    private static Task<FetchedPage> FetchWithOneSecondTimeout(HttpMessageHandler server) =>
        new HttpPageFetcher(
            new HttpClient(server),
            Microsoft.Extensions.Options.Options.Create(new CrawlerOptions
            {
                HttpTimeoutSeconds = 1, HttpRetryCount = 1, HttpRetryBaseDelayMs = 0
            }),
            NullLogger<HttpPageFetcher>.Instance).FetchAsync(Url, "site.test", CancellationToken.None);

    [Fact]
    public async Task A_timeout_is_retried_and_the_second_attempt_can_succeed()
    {
        var server = new HangingServer(hangingRequests: 1);

        Assert.Equal("<p>ok</p>", (await FetchWithOneSecondTimeout(server)).Html);
        Assert.Equal(2, server.Requests);
    }

    [Fact]
    public async Task A_server_that_never_answers_gives_a_transient_error_after_the_retries()
    {
        var server = new HangingServer(hangingRequests: int.MaxValue);

        var error = await Assert.ThrowsAsync<TransientFetchException>(() => FetchWithOneSecondTimeout(server));

        Assert.Equal("timed out after 1 seconds", error.Message);
        Assert.Null(error.StatusCode); // no HTTP response at all
        Assert.Equal(2, server.Requests); // the first attempt + 1 retry
    }

    [Fact]
    public async Task An_image_is_not_html()
    {
        var server = new FakeServer(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent([0x89, 0x50, 0x4E, 0x47]) { Headers = { ContentType = new("image/png") } }
        });

        var error = await Assert.ThrowsAsync<NotHtmlException>(() => Fetch(server));

        Assert.Equal(("is not HTML (image/png)", 200), (error.Message, error.StatusCode));
        Assert.Single(server.Requests); // not retried: it is a permanent error
    }

    [Fact]
    public async Task A_response_without_a_content_type_is_not_html()
    {
        var server = new FakeServer(() => new HttpResponseMessage(HttpStatusCode.OK)
        {
            Content = new ByteArrayContent(Encoding.UTF8.GetBytes("<p>looks like html</p>"))
        });

        var error = await Assert.ThrowsAsync<NotHtmlException>(() => Fetch(server));

        Assert.Equal("is not HTML (no content type)", error.Message);
    }
}
