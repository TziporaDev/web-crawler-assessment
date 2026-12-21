using Crawler.Core;

namespace Crawler.Tests;

public class CrawlerExceptionsTests
{
    [Fact]
    public void Job_not_found_has_the_job_id_and_a_clear_message()
    {
        var jobId = Guid.NewGuid();

        var exception = new JobNotFoundException(jobId);

        Assert.Equal(jobId, exception.JobId);
        Assert.Equal($"Job {jobId} does not exist", exception.Message);
    }

    [Fact]
    public void Transient_fetch_error_keeps_the_original_cause()
    {
        var timeout = new TimeoutException();

        var exception = new TransientFetchException("Timeout", innerException: timeout);

        Assert.Same(timeout, exception.InnerException);
        Assert.Null(exception.StatusCode);
    }

    [Fact]
    public void Fetch_errors_keep_the_status_code()
    {
        Assert.Equal(503, new TransientFetchException("Unavailable", 503).StatusCode);
        Assert.Equal(404, new PermanentFetchException("Not found", 404).StatusCode);
    }

    // If a permanent error were also a transient one, the worker would retry a 404.
    [Fact]
    public void Permanent_and_transient_errors_are_separate_types()
    {
        Assert.IsNotAssignableFrom<TransientFetchException>(new PermanentFetchException("Not found", 404));
        Assert.IsNotAssignableFrom<PermanentFetchException>(new TransientFetchException("Unavailable", 503));
    }

    [Fact]
    public void Both_fetch_errors_share_one_base_class_with_the_status_code()
    {
        FetchException[] errors =
            [new PermanentFetchException("returned 404", 404), new TransientFetchException("timed out"), new NotHtmlException("image/png", 200)];

        Assert.Equal([404, null, 200], errors.Select(error => error.StatusCode));
    }

    [Fact]
    public void All_exceptions_in_core_extend_the_base_class() =>
        Assert.All(
            typeof(CrawlerException).Assembly.GetExportedTypes().Where(type => type.IsAssignableTo(typeof(Exception))),
            type => Assert.True(type.IsAssignableTo(typeof(CrawlerException)), type.Name));
}
