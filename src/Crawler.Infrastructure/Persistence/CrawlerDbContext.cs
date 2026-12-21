using Crawler.Core;
using Crawler.Core.Entities;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Storage.ValueConversion;

namespace Crawler.Infrastructure.Persistence;

public class CrawlerDbContext(DbContextOptions<CrawlerDbContext> options) : DbContext(options)
{
    public DbSet<Job> Jobs => Set<Job>();
    public DbSet<Page> Pages => Set<Page>();
    public DbSet<Edge> Edges => Set<Edge>();
    public DbSet<OutboxMessage> OutboxMessages => Set<OutboxMessage>();

    protected override void ConfigureConventions(ModelConfigurationBuilder configuration) =>
        configuration.Properties<DateTime>().HaveConversion<UtcConverter>();

    // Tables and indexes: docs/DESIGN.md section 3.
    protected override void OnModelCreating(ModelBuilder model)
    {
        model.Entity<Job>(job =>
        {
            job.Property(j => j.Url).HasMaxLength(ColumnLimits.Url);
            job.Property(j => j.StartHost).HasMaxLength(255);
            job.Property(j => j.FailureReason).HasMaxLength(ColumnLimits.Message);
            job.Property(j => j.Status).HasConversion<string>().HasMaxLength(20);
            job.Property(j => j.LeaseOwner).HasMaxLength(200);
            job.Property(j => j.AverageRatio).HasPrecision(5, 4);

            job.HasIndex(j => j.CreatedAt).IsDescending();
            job.HasIndex(j => j.CompletedAt);
            job.HasIndex(j => new { j.Status, j.LeaseUntil });
        });

        model.Entity<Page>(page =>
        {
            // All pages of one job are stored together, so the tree query reads one range of the table.
            page.HasKey(p => p.Id).IsClustered(false);
            page.HasIndex(p => new { p.JobId, p.Id }).IsUnique().IsClustered().HasDatabaseName("CX_Pages_JobId_Id");

            page.Property(p => p.NormalizedUrl).HasMaxLength(ColumnLimits.Url);
            page.Property(p => p.Error).HasMaxLength(ColumnLimits.Message);
            page.Property(p => p.UrlHash).HasColumnType("binary(32)");
            page.Property(p => p.DomainLinkRatio).HasPrecision(5, 4); // 0.0000 - 1.0000

            page.HasIndex(p => new { p.JobId, p.UrlHash }).IsUnique().HasDatabaseName("UX_Pages_JobId_UrlHash");

            // DELETE BEHAVIOR OF THE FOREIGN KEYS (DESIGN.md section 3). Only the keys to Jobs cascade:
            // deleting a job deletes its pages, edges and outbox messages. Every key between Pages and Edges
            // (Edges -> Pages twice, Pages -> Pages) is NO ACTION on purpose. SQL Server allows only one cascade
            // path from a table to another table, and a second path (Jobs -> Edges and Jobs -> Pages -> Edges) is
            // rejected when the migration runs ("may cause cycles or multiple cascade paths"). It is safe
            // because the cascade from Jobs removes all the rows in one statement, and NO ACTION is checked at the
            // end of the statement. Deleting a single page by hand is blocked while a row still points to it.
            page.HasOne<Job>().WithMany().HasForeignKey(p => p.JobId).OnDelete(DeleteBehavior.Cascade);
            // The page that first found this page (the tree). Null for the start page.
            page.HasOne<Page>().WithMany().HasForeignKey(p => p.DiscoveredFromPageId).OnDelete(DeleteBehavior.NoAction);
        });

        model.Entity<Edge>(edge =>
        {
            edge.HasKey(e => new { e.JobId, e.ParentPageId, e.ChildPageId });

            edge.HasOne<Job>().WithMany().HasForeignKey(e => e.JobId).OnDelete(DeleteBehavior.Cascade);
            // NO ACTION: see the comment at the foreign keys of Pages.
            edge.HasOne<Page>().WithMany().HasForeignKey(e => e.ParentPageId).OnDelete(DeleteBehavior.NoAction);
            edge.HasOne(e => e.ChildPage).WithMany().HasForeignKey(e => e.ChildPageId).OnDelete(DeleteBehavior.NoAction);
        });

        model.Entity<OutboxMessage>(message =>
        {
            message.Property(m => m.Topic).HasMaxLength(249); // Kafka's limit

            message.HasIndex(m => m.MessageId).IsUnique().HasDatabaseName("UX_OutboxMessages_MessageId");
            message.HasIndex(m => m.CreatedAt)
                .HasFilter("[SentAt] IS NULL")
                .HasDatabaseName("IX_OutboxMessages_SentAt");

            message.HasOne<Job>().WithMany().HasForeignKey(m => m.JobId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    /// <summary>datetime2 has no time zone, so mark values as UTC when reading (JSON then ends with "Z").</summary>
    private class UtcConverter() : ValueConverter<DateTime, DateTime>(
        value => value,
        value => DateTime.SpecifyKind(value, DateTimeKind.Utc));
}
