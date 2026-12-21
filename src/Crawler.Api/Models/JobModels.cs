using Crawler.Core.Entities;

namespace Crawler.Api.Models;

public record CreateJobRequest(string? Url, int? MaxDepth);

public record CreateJobResponse(Guid JobId);

public record JobResponse(
    Guid JobId,
    string Url,
    int MaxDepth,
    JobStatus Status,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    int PagesCrawled,
    int PagesFailed,
    long? DurationMs,
    decimal? AverageRatio,
    string? FailureReason);
