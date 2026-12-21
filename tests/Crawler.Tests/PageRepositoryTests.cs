using System.Data.Common;
using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Diagnostics;

namespace Crawler.Tests;

/// <summary>SaveVisit against a real (SQLite) database: how links become pages and edges.</summary>
public sealed class PageRepositoryTests : IDisposable
{
    private readonly SqliteDatabase _database = new();

    public void Dispose() => _database.Dispose();

    private async Task<(Guid JobId, long StartPageId)> CreateJobWithStartPage(string startUrl = "https://a.test/")
    {
        await using var db = _database.CreateContext();
        var job = new Job { Url = startUrl, StartHost = "a.test", MaxDepth = 2 };
        db.Jobs.Add(job);
        await db.SaveChangesAsync();
        await new PageRepository(db).EnsureStartPageAsync(job.Id, startUrl, CancellationToken.None);
        return (job.Id, (await db.Pages.SingleAsync(page => page.JobId == job.Id)).Id);
    }

    private async Task<List<Page>> Visit(
        Guid jobId, long pageId, string[] links, params IInterceptor[] interceptors)
    {
        await using var db = _database.CreateContext(interceptors);
        var page = await db.Pages.AsNoTracking().SingleAsync(p => p.Id == pageId);
        page.IsCrawled = true;
        return await new PageRepository(db).SaveVisitAsync(
            page, links.Select(url => new PageLink(url, true)).ToList(), CancellationToken.None);
    }

    private async Task<(List<Page> Pages, List<Edge> Edges)> Load(Guid jobId)
    {
        await using var db = _database.CreateContext();
        return (await db.Pages.Where(p => p.JobId == jobId).OrderBy(p => p.Id).ToListAsync(),
                await db.Edges.Where(e => e.JobId == jobId).ToListAsync());
    }

    [Fact]
    public async Task New_links_become_pages_and_edges_and_are_returned()
    {
        var (jobId, start) = await CreateJobWithStartPage();

        var added = await Visit(jobId, start, ["https://a.test/x", "https://a.test/y"]);

        var (pages, edges) = await Load(jobId);
        Assert.Equal(["https://a.test/x", "https://a.test/y"], added.Select(p => p.NormalizedUrl));
        Assert.Equal(3, pages.Count);
        Assert.All(added, p => Assert.Equal((start, 1), (p.DiscoveredFromPageId, p.Depth)));
        Assert.Equal(2, edges.Count);
    }

    [Fact]
    public async Task A_link_to_a_page_that_is_already_saved_only_adds_an_edge()
    {
        var (jobId, start) = await CreateJobWithStartPage();
        var x = (await Visit(jobId, start, ["https://a.test/x"])).Single();

        // The page x links back to the start page and to a new page.
        var added = await Visit(jobId, x.Id, ["https://a.test/", "https://a.test/z"]);

        var (pages, edges) = await Load(jobId);
        Assert.Equal(["https://a.test/z"], added.Select(p => p.NormalizedUrl));
        Assert.Equal(3, pages.Count);
        Assert.Contains(edges, e => (e.ParentPageId, e.ChildPageId) == (x.Id, start));
    }

    [Fact]
    public async Task A_page_that_links_to_itself_gets_an_edge_to_itself_and_no_new_page()
    {
        var (jobId, start) = await CreateJobWithStartPage();

        var added = await Visit(jobId, start, ["https://a.test/", "https://a.test/x"]);

        var (pages, edges) = await Load(jobId);
        Assert.Equal(["https://a.test/x"], added.Select(p => p.NormalizedUrl));
        Assert.Equal(2, pages.Count);
        Assert.Contains(edges, e => (e.ParentPageId, e.ChildPageId) == (start, start));
    }

    [Fact]
    public async Task Saving_the_same_visit_twice_changes_nothing()
    {
        var (jobId, start) = await CreateJobWithStartPage();
        string[] links = ["https://a.test/x", "https://a.test/y"];
        await Visit(jobId, start, links);
        var before = await Load(jobId);

        var added = await Visit(jobId, start, links);

        var after = await Load(jobId);
        Assert.Empty(added);
        Assert.Equal(before.Pages.Count, after.Pages.Count);
        Assert.Equal(before.Edges.Count, after.Edges.Count);
    }

    [Fact]
    public async Task The_same_url_in_another_job_is_a_different_page()
    {
        var (jobA, startA) = await CreateJobWithStartPage();
        var (jobB, startB) = await CreateJobWithStartPage();
        await Visit(jobA, startA, ["https://a.test/x"]);

        var added = await Visit(jobB, startB, ["https://a.test/x"]);

        Assert.Equal(["https://a.test/x"], added.Select(p => p.NormalizedUrl));
        Assert.Equal(2, (await Load(jobA)).Pages.Count);
        Assert.Equal(2, (await Load(jobB)).Pages.Count);
        Assert.Equal(added.Single().Id, (await Load(jobB)).Edges.Single().ChildPageId);
    }

    [Fact]
    public async Task The_lookup_asks_only_for_the_hashes_of_the_links_of_this_page()
    {
        var (jobId, start) = await CreateJobWithStartPage();
        await Visit(jobId, start, Enumerable.Range(0, 50).Select(i => $"https://a.test/{i}").ToArray());
        var capture = new CommandCapture();

        await Visit(jobId, start, ["https://a.test/0"], capture);

        // The lookup reads only Id and UrlHash, for the hashes in the list. Without the filter it would read all
        // 51 pages of the job.
        var lookup = Assert.Single(
            capture.Commands, sql => sql.ReplaceLineEndings(" ").StartsWith("SELECT \"p\".\"Id\", \"p\".\"UrlHash\" FROM \"Pages\""));
        Assert.Contains("\"JobId\" = @", lookup);
        Assert.Contains("\"UrlHash\" IN (", lookup);
    }

    private sealed class CommandCapture : DbCommandInterceptor
    {
        public List<string> Commands { get; } = [];

        public override InterceptionResult<DbDataReader> ReaderExecuting(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result)
        {
            Commands.Add(command.CommandText);
            return result;
        }

        public override ValueTask<InterceptionResult<DbDataReader>> ReaderExecutingAsync(
            DbCommand command, CommandEventData eventData, InterceptionResult<DbDataReader> result,
            CancellationToken cancellationToken = default)
        {
            Commands.Add(command.CommandText);
            return ValueTask.FromResult(result);
        }
    }
}
