using Crawler.Api.Models;
using Crawler.Api.Services;
using Microsoft.AspNetCore.Mvc;

namespace Crawler.Api.Controllers;

[ApiController]
[Route("api/jobs")]
public class JobsController(JobService service) : ControllerBase
{
    [HttpPost]
    public async Task<ActionResult<CreateJobResponse>> Create(CreateJobRequest request, CancellationToken cancellationToken)
    {
        var jobId = await service.CreateAsync(request, cancellationToken);
        return AcceptedAtAction(nameof(Get), new { id = jobId }, new CreateJobResponse(jobId));
    }

    // No {id:guid} constraint: it would turn an invalid id into 404 instead of 400.
    [HttpGet("{id}")]
    public Task<JobResponse> Get(Guid id, CancellationToken cancellationToken) =>
        service.GetAsync(id, cancellationToken);
}
