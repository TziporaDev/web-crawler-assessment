using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;

namespace Crawler.Api.Errors;

public static class ErrorHandlingExtensions
{
    public static IServiceCollection AddErrorHandling(this IServiceCollection services)
    {
        services.AddExceptionHandler<GlobalExceptionHandler>();
        services.AddProblemDetails(options => options.CustomizeProblemDetails = context =>
            context.ProblemDetails.Extensions["traceId"] =
                Activity.Current?.Id ?? context.HttpContext.TraceIdentifier);

        // Broken JSON or an id that is not a GUID never reaches the controller:
        // ASP.NET answers 400 by itself. Give that answer the same shape as our other errors.
        // PostConfigure, because AddControllers() sets its own default.
        services.PostConfigure<ApiBehaviorOptions>(options => options.InvalidModelStateResponseFactory = context =>
        {
            // For broken JSON, ASP.NET also reports "request is required". Prefer the real error.
            var (field, state) = context.ModelState
                .Where(entry => entry.Value?.Errors.Count > 0)
                .OrderBy(entry => entry.Key == "request")
                .First();
            // The message is empty when the JSON could not be read.
            var message = state!.Errors[0].ErrorMessage;
            if (message == "")
            {
                message = "The input was not valid.";
            }

            var problem = new ProblemDetails
            {
                Type = "https://httpstatuses.io/400",
                Title = "Invalid request",
                Status = StatusCodes.Status400BadRequest,
                Detail = $"{field.TrimStart('$', '.')}: {message}".TrimStart(':', ' '),
                Extensions = { ["traceId"] = Activity.Current?.Id ?? context.HttpContext.TraceIdentifier }
            };
            return new BadRequestObjectResult(problem) { ContentTypes = { "application/problem+json" } };
        });
        return services;
    }
}
