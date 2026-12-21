using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Options;
using Crawler.Infrastructure.Persistence;
using Crawler.Worker.Crawling;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crawler.Tests;

/// <summary>Integration tests: the real engine, repositories and SQL, with local HTML files as the website.</summary>
public sealed class CrawlEngineTests : IDisposable
{
    private const string Owner = "test-worker";

    private readonly SqliteDatabase _database = new();
    private readonly FixtureSite _site = new();

    public void Dispose() => _database.Dispose();

    private async Task<Guid> CreateJob(int maxDepth = 2, string url = "https://site.test/")
    {
        await using var db = _database.CreateContext();
        var job = new Job { Url = url, StartHost = new Uri(url).Host, MaxDepth = maxDepth };
        db.Add(job);
        await db.SaveChangesAsync();
        return job.Id;
    }

    /// <summary>Claims the job and crawls it, like the worker does.</summary>
    private async Task Run(Guid jobId, int maxPages = 200, TimeProvider? clock = null)
    {
        await using var db = _database.CreateContext();
        var jobs = new JobRepository(db, TimeProvider.System);
        var claim = await jobs.TryClaimAsync(jobId, Owner, TimeSpan.FromSeconds(30), CancellationToken.None);
        Assert.Equal(ClaimStatus.Claimed, claim.Status);
        var engine = new CrawlEngine(
            _site, new PageRepository(db), jobs,
            Microsoft.Extensions.Options.Options.Create(new CrawlerOptions { MaxPagesPerJob = maxPages }),
            clock ?? TimeProvider.System, NullLogger<CrawlEngine>.Instance);
        try
        {
            await engine.RunAsync(claim.Job!, CancellationToken.None);
        }
        catch (InvalidOperationException)
        {
            await jobs.ReleaseAsync(jobId, Owner, refundAttempt: false, CancellationToken.None);
            throw;
        }
    }

    private async Task<Job> LoadJob(Guid jobId)
    {
        await using var db = _database.CreateContext();
        return await db.Jobs.SingleAsync(job => job.Id == jobId);
    }

    private async Task<Dictionary<string, Page>> LoadPages(Guid jobId)
    {
        await using var db = _database.CreateContext();
        return await db.Pages.Where(page => page.JobId == jobId).ToDictionaryAsync(page => page.NormalizedUrl);
    }

    /// <summary>The whole result as text lines, without ids, so two runs can be compared.</summary>
    private async Task<List<string>> Snapshot(Guid jobId)
    {
        await using var db = _database.CreateContext();
        var pages = await db.Pages.Where(page => page.JobId == jobId).ToListAsync();
        var edges = await db.Edges.Where(edge => edge.JobId == jobId).ToListAsync();
        var urls = pages.ToDictionary(page => page.Id, page => page.NormalizedUrl);
        return pages
            .Select(page => $"{page.NormalizedUrl} from {urls.GetValueOrDefault(page.DiscoveredFromPageId ?? 0)} "
                + $"{page.Depth} {page.IsInternal} {page.IsCrawled} {page.DomainLinkRatio:0.0000} {page.Error}")
            .Concat(edges.Select(edge => $"{urls[edge.ParentPageId]} -> {urls[edge.ChildPageId]}"))
            .Order().ToList();
    }

    [Fact]
    public async Task Crawls_the_site_and_saves_pages_edges_and_ratios()
    {
        var jobId = await CreateJob();
        await Run(jobId);

        Assert.Equal(
            [
                "https://external.test/ from https://site.test/ 1 False False  ",
                "https://site.test/ -> https://external.test/",
                "https://site.test/ -> https://site.test/about",
                "https://site.test/ -> https://site.test/blog",
                "https://site.test/ -> https://site.test/missing",
                "https://site.test/ from  0 True True 0.7500 ",
                "https://site.test/about -> https://site.test/",
                "https://site.test/about -> https://site.test/team",
                "https://site.test/about from https://site.test/ 1 True True 1.0000 ",
                "https://site.test/blog from https://site.test/ 1 True True 0.0000 ",
                "https://site.test/deep from https://site.test/team 3 True False  ",
                "https://site.test/missing from https://site.test/ 1 True False  returned 404",
                "https://site.test/team -> https://external.test/",
                "https://site.test/team -> https://site.test/deep",
                "https://site.test/team from https://site.test/about 2 True True 0.5000 "
            ],
            (await Snapshot(jobId)).Order(StringComparer.Ordinal));

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Completed, 4, 1, false), (job.Status, job.PagesCrawled, job.PagesFailed, job.LimitReached));
        Assert.Equal(0.5625m, job.AverageRatio); // (0.75 + 1 + 0 + 0.5) / 4
        Assert.NotNull(job.CompletedAt);
        Assert.Null(job.LeaseOwner);
    }

    [Fact]
    public async Task Every_url_is_fetched_once_and_external_pages_never()
    {
        await Run(await CreateJob(maxDepth: 5));

        Assert.Equal(_site.Requests.Distinct(), _site.Requests);
        Assert.DoesNotContain(_site.Requests, url => url.Contains("external"));
        Assert.Contains("https://site.test/deep", _site.Requests);
    }

    [Fact]
    public async Task Depth_zero_crawls_only_the_start_page()
    {
        await Run(await CreateJob(maxDepth: 0));

        Assert.Equal(["https://site.test/"], _site.Requests);
    }

    [Fact]
    public async Task Stops_at_the_page_limit()
    {
        var jobId = await CreateJob();
        await Run(jobId, maxPages: 2);

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Completed, 2, true), (job.Status, job.PagesCrawled, job.LimitReached));
        Assert.Equal(2, _site.Requests.Count);
    }

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(2)]
    [InlineData(3)]
    [InlineData(4)]
    public async Task Crash_and_second_run_give_the_same_result_as_one_clean_run(int pagesBeforeCrash)
    {
        var cleanJob = await CreateJob();
        await Run(cleanJob);
        _site.Requests.Clear();

        var crashedJob = await CreateJob();
        _site.CrashAfter = pagesBeforeCrash;
        await Assert.ThrowsAsync<InvalidOperationException>(() => Run(crashedJob));
        Assert.Equal(JobStatus.Running, (await LoadJob(crashedJob)).Status);

        _site.CrashAfter = null;
        await Run(crashedJob);

        Assert.Equal(await Snapshot(cleanJob), await Snapshot(crashedJob));
        Assert.Equal(_site.Requests.Distinct(), _site.Requests); // saved pages are not fetched again
        var (clean, crashed) = (await LoadJob(cleanJob), await LoadJob(crashedJob));
        Assert.Equal(
            (clean.PagesCrawled, clean.PagesFailed, clean.AverageRatio, 2),
            (crashed.PagesCrawled, crashed.PagesFailed, crashed.AverageRatio, crashed.Attempts));
    }

    [Fact]
    public async Task Saving_the_same_visit_twice_adds_no_rows()
    {
        var jobId = await CreateJob();
        await Run(jobId);
        var before = await Snapshot(jobId);

        await using var db = _database.CreateContext();
        var startPage = await db.Pages.AsNoTracking().SingleAsync(page => page.DiscoveredFromPageId == null);
        var discovered = await new PageRepository(db).SaveVisitAsync(
            startPage,
            [new PageLink("https://site.test/about", true), new PageLink("https://external.test/", false)],
            CancellationToken.None);

        Assert.Empty(discovered);
        Assert.Equal(before, await Snapshot(jobId));
    }

    [Fact]
    public async Task Unreachable_start_page_fails_the_job()
    {
        var jobId = await CreateJob(url: "https://site.test/nothing-here");
        await Run(jobId);

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Failed, "Start page returned 404"), (job.Status, job.FailureReason));
        Assert.Null(job.AverageRatio);
    }

    [Fact]
    public async Task Start_page_that_is_not_html_completes_with_ratio_zero()
    {
        _site.Errors["https://site.test/file.pdf"] = new NotHtmlException("application/pdf", 200);
        var jobId = await CreateJob(url: "https://site.test/file.pdf");
        await Run(jobId);

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Completed, 1, 0m), (job.Status, job.PagesCrawled, job.AverageRatio));
    }

    [Fact]
    public async Task Start_page_can_redirect_to_another_host()
    {
        _site.Redirects["https://other.test/"] = "https://site.test/";
        var jobId = await CreateJob(url: "https://other.test/");
        await Run(jobId);

        var job = await LoadJob(jobId);
        Assert.Equal(("https://other.test/", "site.test", 4), (job.Url, job.StartHost, job.PagesCrawled));
        Assert.Equal(0.75m, (await LoadPages(jobId))["https://site.test/"].DomainLinkRatio);
        Assert.DoesNotContain("https://site.test/", _site.Requests); // the link back to home is not a new page
    }

    [Fact]
    public async Task Redirect_to_a_crawled_page_is_not_crawled_again()
    {
        _site.Redirects["https://site.test/blog"] = "https://site.test/about";
        var jobId = await CreateJob();
        await Run(jobId);

        var blog = (await LoadPages(jobId))["https://site.test/blog"];
        Assert.False(blog.IsCrawled);
        Assert.Contains("already crawled", blog.Error);
    }

    [Fact]
    public async Task A_worker_that_lost_its_lease_cannot_change_the_job()
    {
        var jobId = await CreateJob();
        await Run(jobId);
        await using var db = _database.CreateContext();
        var jobs = new JobRepository(db, TimeProvider.System);

        Assert.False(await jobs.FinishAsync(
            jobId, Owner, new JobResult(JobStatus.Failed, "late", new PageStatistics(0, 0, null)),
            CancellationToken.None));
        Assert.Equal(JobStatus.Completed, (await LoadJob(jobId)).Status);
    }

    [Fact]
    public async Task A_link_that_does_not_fit_in_the_column_is_counted_but_not_stored()
    {
        var tooLong = "https://site.test/".PadRight(ColumnLimits.Url + 1, (char)97);
        _site.Html["https://site.test/"] = $"<a href=\"/ok\">ok</a><a href=\"{tooLong}\">long</a>";
        _site.Html["https://site.test/ok"] = "<p>no links</p>";
        var jobId = await CreateJob();

        await Run(jobId);

        var pages = await LoadPages(jobId);
        Assert.Equal(["https://site.test/", "https://site.test/ok"], pages.Keys.Order());
        Assert.Equal(2, pages["https://site.test/"].OutgoingLinks); // the ratio still sees both links
        Assert.Equal(JobStatus.Completed, (await LoadJob(jobId)).Status);
    }

    [Fact]
    public async Task A_long_error_message_is_cut_to_the_column_size()
    {
        _site.Errors["https://site.test/about"] = new PermanentFetchException(new string((char)120, 5000), 500);
        var jobId = await CreateJob();

        await Run(jobId);

        var error = (await LoadPages(jobId))["https://site.test/about"].Error!;
        Assert.Equal(ColumnLimits.Message, error.Length);
        Assert.EndsWith("...", error);
    }

    [Fact]
    public async Task A_start_page_that_redirects_to_a_url_that_does_not_fit_fails_the_job_with_a_reason()
    {
        var longUrl = "https://site.test/".PadRight(ColumnLimits.Url + 1, (char)97);
        _site.Redirects["https://site.test/"] = longUrl;
        _site.Html[longUrl] = "<p>no links</p>";
        var jobId = await CreateJob();

        await Run(jobId);

        var job = await LoadJob(jobId);
        Assert.Equal(JobStatus.Failed, job.Status);
        Assert.Contains("longer than 2048", job.FailureReason);
    }

    [Fact]
    public async Task A_long_failure_reason_is_cut_to_the_column_size()
    {
        var jobId = await CreateJob();
        await Run(jobId);
        await using var db = _database.CreateContext();
        var jobs = new JobRepository(db, TimeProvider.System);
        await jobs.TryClaimAsync(jobId, Owner, TimeSpan.FromSeconds(30), CancellationToken.None); // finished jobs are not claimed

        await db.Jobs.Where(job => job.Id == jobId).ExecuteUpdateAsync(set => set
            .SetProperty(job => job.Status, JobStatus.Running).SetProperty(job => job.LeaseOwner, Owner)
            .SetProperty(job => job.LeaseUntil, DateTime.UtcNow.AddMinutes(1)));
        await jobs.FinishAsync(
            jobId, Owner, new JobResult(JobStatus.Failed, new string((char)121, 5000), new PageStatistics(0, 0, null)),
            CancellationToken.None);

        Assert.Equal(ColumnLimits.Message, (await LoadJob(jobId)).FailureReason!.Length);
    }

    private void ServeSiteOfLeaves(int links)
    {
        _site.Html["https://site.test/"] = string.Concat(Enumerable.Range(1, links).Select(i => $"<a href=\"/{i}\">{i}</a>"));
        foreach (var i in Enumerable.Range(1, links))
        {
            _site.Html[$"https://site.test/{i}"] = "<p>no links</p>";
        }
    }

    [Fact]
    public async Task A_site_with_exactly_the_page_limit_finishes_without_limit_reached()
    {
        ServeSiteOfLeaves(links: 4); // the start page + 4 pages = exactly 5
        var jobId = await CreateJob(maxDepth: 1);

        await Run(jobId, maxPages: 5);

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Completed, 5, false), (job.Status, job.PagesCrawled, job.LimitReached));
    }

    [Fact]
    public async Task A_site_with_one_page_more_than_the_limit_stops_with_limit_reached()
    {
        ServeSiteOfLeaves(links: 5); // 6 pages, the limit is 5
        var jobId = await CreateJob(maxDepth: 1);

        await Run(jobId, maxPages: 5);

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Completed, 5, true), (job.Status, job.PagesCrawled, job.LimitReached));
    }

    [Fact]
    public async Task The_job_time_limit_fails_the_job_and_keeps_the_pages_saved_so_far()
    {
        var clock = new ManualTimeProvider();
        // The 10 minutes pass while the second page is requested (the default limit is 10 minutes).
        _site.BeforeRequest = request =>
        {
            if (request == 2)
            {
                clock.Advance(TimeSpan.FromMinutes(11));
            }
        };
        var jobId = await CreateJob();

        await Run(jobId, clock: clock);

        var job = await LoadJob(jobId);
        Assert.Equal((JobStatus.Failed, "Job time limit reached"), (job.Status, job.FailureReason));
        Assert.NotNull(job.CompletedAt);
        Assert.Null(job.LeaseOwner);
        Assert.Equal(1, job.PagesCrawled); // the start page was saved before the limit
        Assert.True((await LoadPages(jobId))["https://site.test/"].IsCrawled);
    }

    [Fact]
    public async Task A_finished_job_has_created_started_and_completed_times_in_order()
    {
        var jobId = await CreateJob();
        var before = DateTime.UtcNow.AddSeconds(-1);

        await Run(jobId);

        var job = await LoadJob(jobId);
        Assert.NotEqual(default, job.CreatedAt);
        Assert.NotNull(job.StartedAt);
        Assert.NotNull(job.CompletedAt);
        Assert.True(job.CreatedAt >= before, "CreatedAt is set by the interceptor, in UTC");
        Assert.True(job.CreatedAt <= job.StartedAt && job.StartedAt <= job.CompletedAt, "created <= started <= completed");
        Assert.True(job.UpdatedAt >= job.CompletedAt);
        Assert.All([job.CreatedAt, job.StartedAt!.Value, job.CompletedAt!.Value, job.UpdatedAt],
            time => Assert.Equal(DateTimeKind.Utc, time.Kind));
    }
}
