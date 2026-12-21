using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Messages;
using Crawler.Core.Options;
using Crawler.Infrastructure.Persistence;
using Crawler.Worker.Crawling;
using Crawler.Worker.Messaging;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace Crawler.Tests;

public sealed class CrawlJobHandlerTests : IDisposable
{
    private class FakePublisher : IMessagePublisher
    {
        public List<(string Topic, string Key, string Payload, IReadOnlyDictionary<string, string> Headers)> Sent { get; } = [];

        public Task PublishAsync(
            string topic, string key, string payload, IReadOnlyDictionary<string, string> headers,
            CancellationToken cancellationToken)
        {
            Sent.Add((topic, key, payload, headers));
            return Task.CompletedTask;
        }
    }

    private readonly SqliteDatabase _database = new();
    private readonly FixtureSite _site = new();
    private readonly FakePublisher _publisher = new();
    private readonly LogCapture _logs = new();
    private readonly ServiceProvider _services;

    public CrawlJobHandlerTests() => _services = new ServiceCollection()
        .AddLogging(logging => logging.AddProvider(_logs))
        .AddSingleton(TimeProvider.System)
        .AddDbContext<CrawlerDbContext>(_database.Configure)
        .AddScoped<IJobRepository, JobRepository>()
        .AddScoped<IPageRepository, PageRepository>()
        .AddScoped<CrawlEngine>()
        .AddSingleton<IPageFetcher>(_site)
        .AddSingleton<IMessagePublisher>(_publisher)
        .AddSingleton<CrawlJobHandler>()
        .Configure<KafkaOptions>(options => options.RetryDelaySeconds = 0)
        .BuildServiceProvider();

    public void Dispose()
    {
        _services.Dispose();
        _database.Dispose();
    }

    private async Task<Job> CreateJob(Action<Job>? change = null)
    {
        await using var db = _database.CreateContext();
        var job = new Job { Id = Guid.NewGuid(), Url = "https://site.test/", StartHost = "site.test", MaxDepth = 1 };
        change?.Invoke(job);
        db.Add(job);
        await db.SaveChangesAsync();
        return job;
    }

    private Task Handle(Job job) => HandleRaw(job.Id.ToString(), new CrawlJobRequested(
        Guid.NewGuid(), job.Id, job.Url, job.MaxDepth, DateTime.UtcNow, 1).ToJson());

    private Task HandleRaw(string? key, string? payload) =>
        _services.GetRequiredService<CrawlJobHandler>().HandleAsync(key, payload, CancellationToken.None);

    private async Task<Job> Load(Job job)
    {
        await using var db = _database.CreateContext();
        return await db.Jobs.SingleAsync(saved => saved.Id == job.Id);
    }

    [Fact]
    public async Task Same_message_twice_is_crawled_once()
    {
        var job = await CreateJob();

        await Handle(job);
        var requests = _site.Requests.Count;
        await Handle(job);

        Assert.Equal((JobStatus.Completed, 1), ((await Load(job)).Status, (await Load(job)).Attempts));
        Assert.Equal(requests, _site.Requests.Count);
        Assert.Empty(_publisher.Sent);
    }

    [Fact]
    public async Task Waits_for_the_lease_of_a_dead_worker_and_then_finishes_its_job()
    {
        var leaseUntil = DateTime.UtcNow.AddMilliseconds(700);
        var job = await CreateJob(job =>
        {
            job.Status = JobStatus.Running;
            job.LeaseOwner = "dead-worker";
            job.LeaseUntil = leaseUntil;
            job.StartedAt = DateTime.UtcNow;
            job.Attempts = 1;
        });

        await Handle(job);

        var saved = await Load(job);
        Assert.Equal((JobStatus.Completed, 2), (saved.Status, saved.Attempts));
        Assert.True(saved.CompletedAt > leaseUntil);
    }

    [Fact]
    public async Task Crash_is_retried_and_then_goes_to_the_dlq()
    {
        var job = await CreateJob();
        _site.CrashAfter = 1; // the start page works, every later request crashes

        await Handle(job);

        var saved = await Load(job);
        Assert.Equal(
            (JobStatus.Failed, 3, "Processing failed after 3 attempts", 1),
            (saved.Status, saved.Attempts, saved.FailureReason, saved.PagesCrawled));
        var dlq = Assert.Single(_publisher.Sent);
        Assert.Equal(("crawl-jobs-dlq", job.Id.ToString()), (dlq.Topic, dlq.Key));
        Assert.Equal(
            ("crash", "3", "crawl-jobs"),
            (dlq.Headers["error"], dlq.Headers["attempts"], dlq.Headers["originalTopic"]));
    }

    [Fact]
    public async Task Job_that_killed_the_worker_three_times_goes_to_the_dlq_without_another_run()
    {
        var job = await CreateJob(job =>
        {
            job.Status = JobStatus.Running;
            job.LeaseUntil = DateTime.UtcNow.AddMinutes(-1);
            job.Attempts = 3;
        });

        await Handle(job);

        Assert.Equal(JobStatus.Failed, (await Load(job)).Status);
        Assert.Single(_publisher.Sent);
        Assert.Empty(_site.Requests);
    }

    [Fact]
    public async Task Failed_start_page_is_a_result_and_not_a_dlq_message()
    {
        var job = await CreateJob(job => job.Url = "https://site.test/nothing-here");

        await Handle(job);

        Assert.Equal((JobStatus.Failed, 1), ((await Load(job)).Status, (await Load(job)).Attempts));
        Assert.Empty(_publisher.Sent);
    }

    [Theory]
    [InlineData("not json")]
    [InlineData("{}")]
    [InlineData("null")]
    [InlineData(null)]
    [InlineData("""{"jobId":"6f9619ff-8b86-d011-b42d-00c04fc964ff","schemaVersion":99}""")]
    public async Task Poison_message_goes_to_the_dlq_and_fails_the_job_of_its_key(string? payload)
    {
        var job = await CreateJob();

        await HandleRaw(job.Id.ToString(), payload);

        var dlq = Assert.Single(_publisher.Sent);
        Assert.Equal(("crawl-jobs-dlq", payload ?? ""), (dlq.Topic, dlq.Payload));
        var saved = await Load(job);
        Assert.Equal(JobStatus.Failed, saved.Status);
        Assert.StartsWith("The job message is invalid", saved.FailureReason);
    }

    [Fact]
    public async Task Poison_message_without_a_key_still_goes_to_the_dlq()
    {
        await HandleRaw(null, "not json");

        Assert.Single(_publisher.Sent);
    }

    [Fact]
    public async Task Shutdown_releases_the_job_without_using_an_attempt()
    {
        var job = await CreateJob();
        using var shutdown = new CancellationTokenSource();
        _site.Errors["https://site.test/"] = new OperationCanceledException();
        await shutdown.CancelAsync();

        await Assert.ThrowsAnyAsync<OperationCanceledException>(() =>
            _services.GetRequiredService<CrawlJobHandler>().HandleAsync(
                job.Id.ToString(),
                new CrawlJobRequested(Guid.NewGuid(), job.Id, job.Url, 1, DateTime.UtcNow, 1).ToJson(),
                shutdown.Token));

        _site.Errors.Clear();
        await Handle(job);
        Assert.Equal((JobStatus.Completed, 1), ((await Load(job)).Status, (await Load(job)).Attempts));
    }

    [Fact]
    public async Task Every_log_line_of_a_job_has_the_job_id_and_the_message_id_in_its_scope()
    {
        var job = await CreateJob();
        var message = new CrawlJobRequested(Guid.NewGuid(), job.Id, job.Url, job.MaxDepth, DateTime.UtcNow, 1);
        await HandleRaw(job.Id.ToString(), message.ToJson());

        var started = _logs.Find("JobStarted");
        Assert.NotNull(started);
        Assert.Contains(started.Scope, item => item.Key == "jobId" && Equals(item.Value, job.Id));
        Assert.Contains(started.Scope, item => item.Key == "messageId" && Equals(item.Value, message.MessageId));
        // Not only JobStarted: every line that the worker wrote while it handled this message.
        var lines = _logs.Entries.Where(entry => entry.Category.StartsWith("Crawler.")).ToList();
        Assert.NotEmpty(lines);
        Assert.All(lines, line => Assert.Contains(line.Scope, item => item.Key == "jobId" && Equals(item.Value, job.Id)));
    }
}
