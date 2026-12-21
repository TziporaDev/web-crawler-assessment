using Crawler.Core.Entities;
using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Tests;

/// <summary>Delete behavior of the foreign keys (DESIGN.md section 3): only Jobs cascades.</summary>
public sealed class ForeignKeyTests : IDisposable
{
    private readonly SqliteDatabase _database = new();

    public void Dispose() => _database.Dispose();

    [Fact]
    public void Only_the_keys_to_Jobs_cascade_and_every_key_to_Pages_is_no_action()
    {
        var model = SqlServerModel.Create();
        var keys = new[] { typeof(Page), typeof(Edge), typeof(OutboxMessage) }
            .SelectMany(entity => model.FindEntityType(entity)!.GetForeignKeys())
            .Select(key => (From: key.DeclaringEntityType.ClrType.Name, To: key.PrincipalEntityType.ClrType.Name,
                key.Properties[0].Name, key.DeleteBehavior))
            .ToList();

        Assert.Equal(
            [
                ("Edge", "Job", "JobId", DeleteBehavior.Cascade),
                ("Edge", "Page", "ParentPageId", DeleteBehavior.NoAction),
                ("Edge", "Page", "ChildPageId", DeleteBehavior.NoAction),
                ("OutboxMessage", "Job", "JobId", DeleteBehavior.Cascade),
                ("Page", "Job", "JobId", DeleteBehavior.Cascade),
                ("Page", "Page", "DiscoveredFromPageId", DeleteBehavior.NoAction),
            ],
            keys.OrderBy(key => key.From, StringComparer.Ordinal).ThenBy(key => key.To, StringComparer.Ordinal)
                .ThenBy(key => key.Name == "ParentPageId" ? 0 : 1).ToList());
    }

    private async Task<(Guid JobId, List<Page> Pages)> CreateJobWithTree()
    {
        await using var db = _database.CreateContext();
        var job = new Job { Url = "https://a.test/", StartHost = "a.test", MaxDepth = 2 };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        var root = new Page { JobId = job.Id, NormalizedUrl = "https://a.test/", IsInternal = true };
        db.Pages.Add(root);
        await db.SaveChangesAsync();
        var child = new Page { JobId = job.Id, NormalizedUrl = "https://a.test/x", DiscoveredFromPageId = root.Id, Depth = 1 };
        db.Pages.Add(child);
        await db.SaveChangesAsync();
        var grandchild = new Page { JobId = job.Id, NormalizedUrl = "https://a.test/y", DiscoveredFromPageId = child.Id, Depth = 2 };
        db.Pages.Add(grandchild);
        db.Edges.AddRange(
            new Edge { JobId = job.Id, ParentPageId = root.Id, ChildPageId = child.Id },
            new Edge { JobId = job.Id, ParentPageId = child.Id, ChildPageId = root.Id }); // a cycle
        await db.SaveChangesAsync();
        return (job.Id, [root, child, grandchild]);
    }

    [Fact]
    public async Task Deleting_a_job_deletes_its_whole_tree_with_cycles_in_one_statement()
    {
        var (jobId, _) = await CreateJobWithTree();
        var (otherJobId, _) = await CreateJobWithTree();
        await using var db = _database.CreateContext();

        await db.Jobs.Where(job => job.Id == jobId).ExecuteDeleteAsync();

        Assert.Empty(await db.Pages.Where(page => page.JobId == jobId).ToListAsync());
        Assert.Empty(await db.Edges.Where(edge => edge.JobId == jobId).ToListAsync());
        Assert.Equal(3, await db.Pages.CountAsync(page => page.JobId == otherJobId)); // the other job is untouched
        Assert.Equal(2, await db.Edges.CountAsync(edge => edge.JobId == otherJobId));
    }

    [Fact]
    public async Task A_page_cannot_be_discovered_from_a_page_that_does_not_exist()
    {
        var (jobId, _) = await CreateJobWithTree();
        await using var db = _database.CreateContext();
        db.Pages.Add(new Page { JobId = jobId, NormalizedUrl = "https://a.test/z", DiscoveredFromPageId = 999_999 });

        await Assert.ThrowsAsync<DbUpdateException>(() => db.SaveChangesAsync());
    }

    [Fact]
    public async Task A_page_that_other_pages_were_discovered_from_cannot_be_deleted_alone()
    {
        var (_, pages) = await CreateJobWithTree();
        await using var db = _database.CreateContext();
        var rootId = pages[0].Id;

        // ExecuteDelete is not wrapped in DbUpdateException: the database error comes straight through.
        await Assert.ThrowsAsync<Microsoft.Data.Sqlite.SqliteException>(
            () => db.Pages.Where(page => page.Id == rootId).ExecuteDeleteAsync());
    }
}
