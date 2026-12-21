using System.Net;
using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Crawler.Api.Services;
using Crawler.Infrastructure.Persistence;
using Crawler.Worker.Crawling;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Diagnostics.HealthChecks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Crawler.Tests;

/// <summary>
/// The real API and worker applications in memory (WebApplicationFactory): the real routes, filters, error handler and
/// health checks. Only the outside world is replaced: SQLite instead of SQL Server, and no Kafka (so the hosted
/// services, which publish to or consume from Kafka, are removed).
/// </summary>
public static class TestHost
{
    static TestHost() =>
        // AddCrawlerDatabase needs a connection string at startup. It is not used: the context is replaced.
        Environment.SetEnvironmentVariable("ConnectionStrings__Crawler", "Server=not-used;Database=not-used");

    public static void Replace(IWebHostBuilder builder, SqliteDatabase database, LogCapture logs)
    {
        builder.ConfigureLogging(logging => logging.AddProvider(logs));
        builder.ConfigureServices(services =>
        {
            services.RemoveAll<DbContextOptions<CrawlerDbContext>>();
            services.RemoveAll<DbContextOptions>();
            services.RemoveAll<CrawlerDbContext>();
            services.AddDbContext<CrawlerDbContext>(database.Configure);
            services.RemoveAll<IHostedService>(); // OutboxPublisher / CrawlJobConsumer need Kafka
            services.Configure<HealthCheckServiceOptions>(options =>
                options.Registrations.Remove(options.Registrations.Single(check => check.Name == "kafka")));
        });
    }
}

public sealed class ApiTests : IDisposable
{
    private readonly SqliteDatabase _database = new();
    private readonly LogCapture _logs = new();
    private readonly WebApplicationFactory<JobService> _factory;
    private readonly HttpClient _client;

    public ApiTests()
    {
        _factory = new WebApplicationFactory<JobService>().WithWebHostBuilder(
            builder => TestHost.Replace(builder, _database, _logs));
        _client = _factory.CreateClient();
    }

    public void Dispose()
    {
        _client.Dispose();
        _factory.Dispose();
        _database.Dispose();
    }

    private static StringContent Json(string json) => new(json, Encoding.UTF8, "application/json");

    private static async Task<JsonElement> ReadProblem(HttpResponseMessage response)
    {
        Assert.Equal("application/problem+json", response.Content.Headers.ContentType?.MediaType);
        return await response.Content.ReadFromJsonAsync<JsonElement>();
    }

    [Fact]
    public async Task Post_a_valid_job_returns_202_with_a_location_and_the_job_id()
    {
        var response = await _client.PostAsync("/api/jobs", Json("""{"url":"https://example.com","maxDepth":1}"""));

        Assert.Equal(HttpStatusCode.Accepted, response.StatusCode);
        var jobId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetGuid();
        Assert.NotEqual(Guid.Empty, jobId);
        Assert.EndsWith($"/api/jobs/{jobId}", response.Headers.Location?.AbsolutePath);

        // The Location works: the new job is Pending.
        var job = await _client.GetFromJsonAsync<JsonElement>(response.Headers.Location);
        Assert.Equal(("Pending", 1), (job.GetProperty("status").GetString(), job.GetProperty("maxDepth").GetInt32()));
    }

    [Theory]
    [InlineData("""{"url":"not a url"}""")]
    [InlineData("""{"url":"http://localhost"}""")]
    [InlineData("""{"url":"https://example.com","maxDepth":99}""")]
    [InlineData("""{}""")]
    public async Task Post_an_invalid_body_returns_400_with_problem_details_and_a_trace_id(string body)
    {
        var response = await _client.PostAsync("/api/jobs", Json(body));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var problem = await ReadProblem(response);
        Assert.Equal(400, problem.GetProperty("status").GetInt32());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("detail").GetString()), "a clear message");
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
    }

    [Fact]
    public async Task Post_a_body_that_is_not_json_returns_400_without_internal_details()
    {
        var response = await _client.PostAsync("/api/jobs", Json("{ this is not json"));

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        var text = await response.Content.ReadAsStringAsync();
        Assert.DoesNotContain("System.", text);
        Assert.DoesNotContain("   at ", text); // no stack trace
    }

    [Fact]
    public async Task A_job_id_that_is_not_a_guid_returns_400()
    {
        var response = await _client.GetAsync("/api/jobs/not-a-guid");

        Assert.Equal(HttpStatusCode.BadRequest, response.StatusCode);
        Assert.Equal(400, (await ReadProblem(response)).GetProperty("status").GetInt32());
    }

    [Fact]
    public async Task An_unknown_job_id_returns_404_with_the_job_id_and_a_trace_id()
    {
        var unknown = Guid.NewGuid();

        var response = await _client.GetAsync($"/api/jobs/{unknown}");

        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode);
        var problem = await ReadProblem(response);
        Assert.Equal(404, problem.GetProperty("status").GetInt32());
        Assert.Equal(unknown.ToString(), problem.GetProperty("jobId").GetString());
        Assert.False(string.IsNullOrWhiteSpace(problem.GetProperty("traceId").GetString()));
        Assert.Contains(unknown.ToString(), problem.GetProperty("detail").GetString());
    }

    [Fact]
    public async Task The_tree_of_an_unknown_job_returns_404_too()
    {
        Assert.Equal(HttpStatusCode.NotFound, (await _client.GetAsync($"/api/jobs/{Guid.NewGuid()}/tree")).StatusCode);
    }

    [Fact]
    public async Task The_job_id_is_in_the_log_scope_of_JobCreated()
    {
        var response = await _client.PostAsync("/api/jobs", Json("""{"url":"https://example.com"}"""));
        var jobId = (await response.Content.ReadFromJsonAsync<JsonElement>()).GetProperty("jobId").GetGuid();

        var created = _logs.Find("JobCreated");

        Assert.NotNull(created);
        Assert.Contains(created.Scope, item => item.Key == "jobId" && Equals(item.Value, jobId));
    }

    [Fact]
    public async Task The_api_has_a_health_endpoint()
    {
        var response = await _client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }
}

public sealed class WorkerHostTests : IDisposable
{
    private readonly SqliteDatabase _database = new();
    private readonly WebApplicationFactory<CrawlEngine> _factory;

    public WorkerHostTests() => _factory = new WebApplicationFactory<CrawlEngine>().WithWebHostBuilder(
        builder => TestHost.Replace(builder, _database, new LogCapture()));

    public void Dispose()
    {
        _factory.Dispose();
        _database.Dispose();
    }

    [Fact]
    public async Task The_worker_has_a_health_endpoint()
    {
        using var client = _factory.CreateClient();

        var response = await client.GetAsync("/health");

        Assert.Equal(HttpStatusCode.OK, response.StatusCode);
        Assert.Equal("Healthy", await response.Content.ReadAsStringAsync());
    }

    [Fact]
    public async Task The_worker_exposes_metrics()
    {
        using var client = _factory.CreateClient();

        Assert.Equal(HttpStatusCode.OK, (await client.GetAsync("/metrics")).StatusCode);
    }
}
