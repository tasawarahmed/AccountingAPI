using AccountingApi.Common;
using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/jobs")]
[Authorize]
public class JobsController : ControllerBase
{
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public JobsController(IJobService jobService, ICurrentUser currentUser)
    {
        _jobService = jobService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<JobResponse>>> List(
        [FromQuery] int? branchId, [FromQuery] int? costCenterId, [FromQuery] string? status, CancellationToken ct)
    {
        if (costCenterId is not null)
            _currentUser.EnsureCostCenterAccess(branchId ?? 0, costCenterId.Value);
        else if (branchId is not null)
            _currentUser.EnsureBranchAccess(branchId.Value);
        else if (!_currentUser.HasCompanyWideBranchAccess)
            throw new ValidationException("Your access is limited to specific branches or cost centers -- pass a branchId or costCenterId filter.");

        return Ok(await _jobService.ListAsync(branchId, costCenterId, status, ct));
    }

    [HttpGet("{jobId:int}")]
    public async Task<ActionResult<JobResponse>> Get(int jobId, CancellationToken ct)
    {
        var job = await _jobService.GetAsync(jobId, ct);
        _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        return Ok(job);
    }

    [HttpPost]
    [Authorize(Policy = "Permission:JOB_MANAGE")]
    public async Task<ActionResult<JobResponse>> Create(JobCreateRequest request, CancellationToken ct)
    {
        var created = await _jobService.CreateAsync(request, ct);
        // Access is checked after creation since CostCenterId (not BranchId) is
        // what the caller supplies -- the branch is only known once resolved.
        _currentUser.EnsureCostCenterAccess(created.BranchId, created.CostCenterId);
        return CreatedAtAction(nameof(Get), new { jobId = created.JobId }, created);
    }

    [HttpPost("{jobId:int}/close")]
    [Authorize(Policy = "Permission:JOB_CLOSE")]
    public async Task<ActionResult<JobResponse>> Close(int jobId, JobCloseRequest request, CancellationToken ct)
    {
        var job = await _jobService.GetAsync(jobId, ct);
        _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        return Ok(await _jobService.CloseAsync(jobId, request, _currentUser.UserId, ct));
    }
}
