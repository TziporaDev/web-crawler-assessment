using Crawler.Infrastructure.Persistence;
using Microsoft.Data.Sqlite;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Tests;

/// <summary>A real relational database in memory: unlike EF InMemory, it checks unique indexes and foreign keys.</summary>
public sealed class SqliteDatabase : IDisposable
{
    private readonly string _connectionString = $"Data Source=file:{Guid.NewGuid():N}?mode=memory&cache=shared";
    private readonly SqliteConnection _keepAlive; // the database is deleted when the last connection closes

    public SqliteDatabase()
    {
        _keepAlive = new SqliteConnection(_connectionString);
        _keepAlive.Open();
        using var db = CreateContext();
        db.Database.EnsureCreated();
    }

    public void Configure(DbContextOptionsBuilder options) => options
        .UseSqlite(_connectionString)
        .AddInterceptors(new AuditInterceptor(TimeProvider.System));

    public CrawlerDbContext CreateContext(params Microsoft.EntityFrameworkCore.Diagnostics.IInterceptor[] extraInterceptors)
    {
        var options = new DbContextOptionsBuilder<CrawlerDbContext>();
        Configure(options);
        options.AddInterceptors(extraInterceptors);
        return new CrawlerDbContext(options.Options);
    }

    public void Dispose() => _keepAlive.Dispose();
}
