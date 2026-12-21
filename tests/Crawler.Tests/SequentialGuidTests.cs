using System.Data.SqlTypes;
using Crawler.Core;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Tests;

public class SequentialGuidTests
{
    [Fact]
    public void Ids_grow_in_the_order_that_sql_server_sorts_them()
    {
        // SqlGuid compares the way SQL Server sorts uniqueidentifier. A plain Guid comparison is different.
        var ids = Enumerable.Range(0, 5000).Select(_ => SequentialGuid.Next()).ToList();

        Assert.Equal(ids.Count, ids.Distinct().Count());
        for (var i = 1; i < ids.Count; i++)
        {
            Assert.True(new SqlGuid(ids[i - 1]).CompareTo(new SqlGuid(ids[i])) < 0, $"id {i} is not after id {i - 1}");
        }
    }

    [Fact]
    public async Task An_id_created_later_is_greater_also_when_time_has_passed()
    {
        var first = SequentialGuid.Next();
        await Task.Delay(30);
        var second = SequentialGuid.Next();

        Assert.True(new SqlGuid(first).CompareTo(new SqlGuid(second)) < 0);
    }

    [Fact]
    public void Ids_from_many_threads_are_unique()
    {
        var ids = new System.Collections.Concurrent.ConcurrentBag<Guid>();
        Parallel.For(0, 20_000, _ => ids.Add(SequentialGuid.Next()));

        Assert.Equal(20_000, ids.Distinct().Count());
    }

    [Fact]
    public void Jobs_id_is_the_clustered_primary_key()
    {
        // A clustered key that grows: SequentialGuid.Next() in the service (and EF's own sequential generator for
        // jobs created without an id) always append at the end of the table.
        var key = SqlServerModel.Create().FindEntityType(typeof(Crawler.Core.Entities.Job))!.FindPrimaryKey()!;

        Assert.Equal("Id", Assert.Single(key.Properties).Name);
        Assert.Null(key.IsClustered()); // the default on SQL Server: the primary key is clustered
    }
}
