using Crawler.Core.Entities;
using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Tests;

public class PersistenceTests
{
    private class TestClock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 1, 1, 10, 0, 0, TimeSpan.Zero);
        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly TestClock _clock = new();

    // In memory: enough for the interceptor. SQL rules (unique, cascade) need a real SQL Server.
    private CrawlerDbContext CreateDb() => new(new DbContextOptionsBuilder<CrawlerDbContext>()
        .UseInMemoryDatabase(Guid.NewGuid().ToString())
        .AddInterceptors(new AuditInterceptor(_clock))
        .Options);

    private static Job NewJob() => new() { Url = "https://example.com/", StartHost = "example.com" };

    [Fact]
    public async Task Insert_sets_both_audit_columns()
    {
        await using var db = CreateDb();
        var job = NewJob();
        db.Add(job);

        await db.SaveChangesAsync();

        Assert.Equal(_clock.Now.UtcDateTime, job.CreatedAt);
        Assert.Equal(_clock.Now.UtcDateTime, job.UpdatedAt);
    }

    [Fact]
    public async Task Update_changes_only_UpdatedAt()
    {
        await using var db = CreateDb();
        var job = NewJob();
        db.Add(job);
        await db.SaveChangesAsync();
        var createdAt = job.CreatedAt;

        _clock.Now = _clock.Now.AddMinutes(5);
        job.Status = JobStatus.Running;
        await db.SaveChangesAsync();

        Assert.Equal(createdAt, job.CreatedAt);
        Assert.Equal(createdAt.AddMinutes(5), job.UpdatedAt);
    }

    [Fact]
    public void Every_table_has_audit_columns()
    {
        using var db = CreateDb();

        Assert.All(db.Model.GetEntityTypes(), table =>
            Assert.True(table.ClrType.IsAssignableTo(typeof(AuditableEntity)), table.Name));
    }

    [Fact]
    public void Url_hash_follows_the_url()
    {
        var about = new Page { NormalizedUrl = "https://example.com/about" };
        var team = new Page { NormalizedUrl = "https://example.com/team" };

        Assert.Equal(32, about.UrlHash.Length);
        Assert.Equal(Page.HashUrl("https://example.com/about"), about.UrlHash);
        Assert.NotEqual(about.UrlHash, team.UrlHash);
    }
}
