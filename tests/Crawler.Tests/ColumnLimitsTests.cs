using System.ComponentModel.DataAnnotations;
using Crawler.Core;
using Crawler.Core.Entities;
using Crawler.Core.Options;
using Microsoft.EntityFrameworkCore;

namespace Crawler.Tests;

public class ColumnLimitsTests
{
    [Theory]
    [InlineData(typeof(Job), nameof(Job.Url), "nvarchar(2048)")]
    [InlineData(typeof(Page), nameof(Page.NormalizedUrl), "nvarchar(2048)")]
    [InlineData(typeof(Job), nameof(Job.FailureReason), "nvarchar(1000)")]
    [InlineData(typeof(Page), nameof(Page.Error), "nvarchar(1000)")]
    public void The_database_columns_have_the_documented_size(Type entity, string property, string columnType)
    {
        var column = SqlServerModel.Create().FindEntityType(entity)!.FindProperty(property)!;

        Assert.Equal(columnType, column.GetColumnType());
    }

    [Fact]
    public void The_url_limit_option_cannot_be_larger_than_the_column()
    {
        static bool IsValid(int maxUrlLength)
        {
            var options = new CrawlerOptions { MaxUrlLength = maxUrlLength };
            return Validator.TryValidateObject(options, new ValidationContext(options), [], validateAllProperties: true);
        }

        Assert.True(IsValid(ColumnLimits.Url));
        Assert.False(IsValid(ColumnLimits.Url + 1));
    }

    [Fact]
    public void A_short_text_is_not_changed() => Assert.Equal("short", ColumnLimits.Truncate("short"));

    [Fact]
    public void Null_stays_null() => Assert.Null(ColumnLimits.Truncate(null));

    [Fact]
    public void A_text_of_exactly_the_limit_is_not_changed()
    {
        var text = new string('a', ColumnLimits.Message);

        Assert.Equal(text, ColumnLimits.Truncate(text));
    }

    [Fact]
    public void A_longer_text_is_cut_to_the_limit_and_ends_with_dots()
    {
        var cut = ColumnLimits.Truncate(new string('a', ColumnLimits.Message + 1))!;

        Assert.Equal(ColumnLimits.Message, cut.Length);
        Assert.EndsWith("...", cut);
    }
}
