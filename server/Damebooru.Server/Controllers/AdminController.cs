using Damebooru.Core.Interfaces;
using Damebooru.Server.Extensions;
using Microsoft.AspNetCore.Mvc;

namespace Damebooru.Server.Controllers;

[ApiController]
[Route("api/[controller]")]
public class AdminController : ControllerBase
{
    private readonly IJobService _jobService;

    public AdminController(IJobService jobService)
    {
        _jobService = jobService;
    }

    [HttpGet("jobs")]
    public ActionResult<IEnumerable<JobInfo>> GetJobs()
    {
        return Ok(_jobService.GetActiveJobs());
    }

    [HttpPost("jobs/scan-all")]
    public Task<IActionResult> ScanAll()
        => _jobService.StartJobAsync(JobKeys.ScanAllLibraries).ToHttpResult(jobId => Accepted(new { JobId = jobId }));

    [HttpDelete("jobs/{jobId}")]
    public IActionResult CancelJob(string jobId)
    {
        _jobService.CancelJob(jobId);
        return NoContent();
    }
}
