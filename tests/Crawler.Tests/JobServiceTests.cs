using System.Text.Json;
using Crawler.Api.Models;
using Crawler.Api.Services;
using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Options;
using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Logging.Abstractions;

namespace Crawler.Tests;

public class JobServiceTests
{
    private readonly CrawlerDbContext _db = new(new DbContextOptionsBuilder<CrawlerDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .Options);
    private readonly JobService _service;

    public JobServiceTests() => _service = new JobService(
        new JobRepository(_db),
        new PageRepository(_db),
        Microsoft.Extensions.Options.Options.Create(new CrawlerOptions()),
        Microsoft.Extensions.Options.Options.Create(new KafkaOptions { Topic = "test-topic" }),
        Microsoft.Extensions.Options.Options.Create(new HistoryOptions()),
        TimeProvider.System,
        NullLogger<JobService>.Instance);

    private Task<Guid> Create(string url = "https://Example.com/docs/") =>
        _service.CreateAsync(new CreateJobRequest(url, 1), CancellationToken.None);

    [Fact]
    public async Task Create_saves_a_pending_job_and_its_message()
    {
        var jobId = await Create();

        var job = await _db.Jobs.SingleAsync();
        Assert.Equal((jobId, JobStatus.Pending, "example.com", 1), (job.Id, job.Status, job.StartHost, job.MaxDepth));

        var message = await _db.OutboxMessages.SingleAsync();
        Assert.Equal((jobId, "test-topic", null), (message.JobId, message.Topic, message.SentAt));

        var payload = JsonDocument.Parse(message.Payload).RootElement;
        Assert.Equal(message.MessageId, payload.GetProperty("messageId").GetGuid());
        Assert.Equal(jobId, payload.GetProperty("jobId").GetGuid());
        Assert.Equal("https://Example.com/docs/", payload.GetProperty("url").GetString());
        Assert.Equal(1, payload.GetProperty("maxDepth").GetInt32());
        Assert.Equal(1, payload.GetProperty("schemaVersion").GetInt32());
    }

    [Fact]
    public async Task Same_url_twice_creates_two_jobs()
    {
        Assert.NotEqual(await Create(), await Create());
        Assert.Equal(2, await _db.Jobs.CountAsync());
    }

    [Fact]
    public async Task Invalid_request_saves_nothing()
    {
        await Assert.ThrowsAsync<InvalidCrawlRequestException>(() => Create("http://localhost"));

        Assert.Empty(_db.Jobs);
        Assert.Empty(_db.OutboxMessages);
    }

    [Fact]
    public async Task Get_returns_the_statistics_of_a_finished_job()
    {
        var start = new DateTime(2026, 1, 1, 10, 0, 0, DateTimeKind.Utc);
        var job = new Job
        {
            Id = Guid.NewGuid(), Url = "https://a.com", StartHost = "a.com", Status = JobStatus.Completed,
            StartedAt = start, CompletedAt = start.AddSeconds(3), PagesCrawled = 2
        };
        _db.AddRange(job,
            new Page { JobId = job.Id, NormalizedUrl = "https://a.com/", IsCrawled = true, DomainLinkRatio = 1m },
            new Page { JobId = job.Id, NormalizedUrl = "https://a.com/b", IsCrawled = true, DomainLinkRatio = 0.5m },
            new Page { JobId = job.Id, NormalizedUrl = "https://b.com/" });
        await _db.SaveChangesAsync();

        var response = await _service.GetAsync(job.Id, CancellationToken.None);

        Assert.Equal((3000L, 0.75m), (response.DurationMs, response.AverageRatio));
    }

    [Fact]
    public async Task Get_of_a_new_job_has_no_statistics_yet()
    {
        var response = await _service.GetAsync(await Create(), CancellationToken.None);

        Assert.Equal(JobStatus.Pending, response.Status);
        Assert.Null(response.DurationMs);
        Assert.Null(response.AverageRatio);
    }

    [Fact]
    public Task Get_of_an_unknown_job_throws() =>
        Assert.ThrowsAsync<JobNotFoundException>(() => _service.GetAsync(Guid.NewGuid(), CancellationToken.None));

    [Fact]
    public async Task Tree_of_a_pending_job_is_only_the_start_url()
    {
        var tree = await _service.GetTreeAsync(await Create(), CancellationToken.None);

        Assert.Equal("https://Example.com/docs/", tree.Url);
        Assert.False(tree.IsCrawled);
        Assert.Empty(tree.OutgoingLinks);
        Assert.Empty(tree.Children);
    }

    [Fact]
    public Task Tree_of_an_unknown_job_throws() =>
        Assert.ThrowsAsync<JobNotFoundException>(() => _service.GetTreeAsync(Guid.NewGuid(), CancellationToken.None));

    [Fact]
    public async Task History_is_paged_with_the_most_recent_first()
    {
        for (var minute = 1; minute <= 5; minute++)
        {
            _db.Add(new Job
            {
                Url = $"https://a.com/{minute}", StartHost = "a.com",
                CreatedAt = new DateTime(2026, 1, 1, 10, minute, 0, DateTimeKind.Utc)
            });
        }
        await _db.SaveChangesAsync();

        var first = await _service.GetHistoryAsync(1, 2, CancellationToken.None);
        var last = await _service.GetHistoryAsync(3, 2, CancellationToken.None);
        var afterTheEnd = await _service.GetHistoryAsync(4, 2, CancellationToken.None);

        Assert.Equal(["https://a.com/5", "https://a.com/4"], first.Items.Select(job => job.Url));
        Assert.Equal((1, 2, 5), (first.Page, first.PageSize, first.Total));
        Assert.Equal(["https://a.com/1"], last.Items.Select(job => job.Url));
        Assert.Empty(afterTheEnd.Items);
    }

    [Fact]
    public async Task History_uses_the_default_page_size() =>
        Assert.Equal(20, (await _service.GetHistoryAsync(1, null, CancellationToken.None)).PageSize);

    [Theory]
    [InlineData(0, 20)]
    [InlineData(-1, 20)]
    [InlineData(int.MaxValue, 100)]
    [InlineData(1, 0)]
    [InlineData(1, 101)]
    public Task History_rejects_bad_paging(int page, int pageSize) =>
        Assert.ThrowsAsync<InvalidCrawlRequestException>(
            () => _service.GetHistoryAsync(page, pageSize, CancellationToken.None));
}
