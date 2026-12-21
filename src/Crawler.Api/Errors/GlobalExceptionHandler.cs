using Crawler.Core;
using Microsoft.AspNetCore.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Crawler.Api.Errors;

/// <summary>Turns every exception into a ProblemDetails response (DESIGN.md 6d).</summary>
public class GlobalExceptionHandler(IProblemDetailsService problemDetails, ILogger<GlobalExceptionHandler> logger)
    : IExceptionHandler
{
    public async ValueTask<bool> TryHandleAsync(
        HttpContext context, Exception exception, CancellationToken cancellationToken)
    {
        var (status, title) = exception switch
        {
            InvalidCrawlRequestException => (StatusCodes.Status400BadRequest, "Invalid request"),
            JobNotFoundException => (StatusCodes.Status404NotFound, "Job not found"),
            _ => (StatusCodes.Status500InternalServerError, "Unexpected error")
        };
        var isUnexpected = status == StatusCodes.Status500InternalServerError;
        var jobId = context.Features.Get<IExceptionHandlerFeature>()?.RouteValues?["id"];

        if (isUnexpected)
        {
            using var scope = logger.BeginScope(new Dictionary<string, object?> { ["jobId"] = jobId });
            logger.LogError(exception, "UnexpectedError {method} {path}", context.Request.Method, context.Request.Path);
        }

        var problem = new ProblemDetails
        {
            Type = $"https://httpstatuses.io/{status}",
            Title = title,
            Status = status,
            // Never show the details of an unexpected error to the client.
            Detail = isUnexpected ? "Something went wrong. Use the traceId to find it in the logs." : exception.Message
        };
        if (jobId is not null)
        {
            problem.Extensions["jobId"] = jobId;
        }

        context.Response.StatusCode = status;
        return await problemDetails.TryWriteAsync(new ProblemDetailsContext
        {
            HttpContext = context,
            ProblemDetails = problem
        });
    }
}
