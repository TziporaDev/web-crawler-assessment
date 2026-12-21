using Crawler.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Metadata;

namespace Crawler.Tests;

/// <summary>The EF model as SQL Server sees it (column types, foreign keys). No connection is opened.</summary>
public static class SqlServerModel
{
    public static IModel Create()
    {
        using var db = new CrawlerDbContext(new DbContextOptionsBuilder<CrawlerDbContext>()
            .UseSqlServer("Server=none;Database=none").Options);
        return db.GetService<IDesignTimeModel>().Model;
    }
}
