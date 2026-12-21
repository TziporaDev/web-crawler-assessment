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
    bool LimitReached,
    string? FailureReason);

public record JobSummary(
    Guid JobId,
    string Url,
    JobStatus Status,
    DateTime CreatedAt,
    DateTime? StartedAt,
    DateTime? CompletedAt,
    int PagesCrawled);

public record PagedResponse<T>(IReadOnlyList<T> Items, int Page, int PageSize, int Total);

/// <summary>A page in the tree. Ratio is null for a page that was not crawled.</summary>
public record TreeNode(
    string Url,
    decimal? Ratio,
    bool IsInternal,
    bool IsCrawled,
    int? HttpStatus,
    string? Error,
    IReadOnlyList<string> OutgoingLinks,
    List<TreeNode> Children);
