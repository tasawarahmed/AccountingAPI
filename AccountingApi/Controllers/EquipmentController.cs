using AccountingApi.Common;
using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

/// <summary>
/// Durable, non-consumable equipment (a forklift, scaffolding, a generator)
/// that moves between a branch's store and jobs, and comes back -- unlike
/// /api/materials, which tracks consumables that are used up and never
/// return. See the API guide's Equipment section for the distinction and
/// why these movements never post a journal entry.
/// </summary>
[ApiController]
[Route("api/equipment")]
[Authorize]
public class EquipmentController : ControllerBase
{
    private readonly IEquipmentService _equipmentService;
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public EquipmentController(IEquipmentService equipmentService, IJobService jobService, ICurrentUser currentUser)
    {
        _equipmentService = equipmentService;
        _jobService = jobService;
        _currentUser = currentUser;
    }

    // ---- Masters ----

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<EquipmentResponse>>> List(CancellationToken ct)
        => Ok(await _equipmentService.ListAsync(ct));

    [HttpGet("{equipmentId:int}")]
    public async Task<ActionResult<EquipmentResponse>> Get(int equipmentId, CancellationToken ct)
        => Ok(await _equipmentService.GetAsync(equipmentId, ct));

    [HttpPost]
    [Authorize(Policy = "Permission:EQUIPMENT_MANAGE")]
    public async Task<ActionResult<EquipmentResponse>> Create(EquipmentCreateRequest request, CancellationToken ct)
    {
        var created = await _equipmentService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { equipmentId = created.EquipmentId }, created);
    }

    [HttpPut("{equipmentId:int}")]
    [Authorize(Policy = "Permission:EQUIPMENT_MANAGE")]
    public async Task<ActionResult<EquipmentResponse>> Update(int equipmentId, EquipmentUpdateRequest request, CancellationToken ct)
        => Ok(await _equipmentService.UpdateAsync(equipmentId, request, ct));

    // ---- Location / movement history ----

    [HttpGet("{equipmentId:int}/location")]
    public async Task<ActionResult<IReadOnlyList<EquipmentLocationBalance>>> GetLocation(int equipmentId, CancellationToken ct)
        => Ok(await _equipmentService.GetLocationBalanceAsync(equipmentId, ct));

    [HttpGet("movements")]
    public async Task<ActionResult<IReadOnlyList<EquipmentMovementResponse>>> ListMovements(
        [FromQuery] int? equipmentId, [FromQuery] int? branchId, [FromQuery] int? costCenterId, [FromQuery] int? jobId,
        [FromQuery] string? movementType, [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate, CancellationToken ct)
    {
        if (costCenterId is not null)
            _currentUser.EnsureCostCenterAccess(branchId ?? 0, costCenterId.Value);
        else if (jobId is not null)
        {
            var job = await _jobService.GetAsync(jobId.Value, ct);
            _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        }
        else if (branchId is not null)
            _currentUser.EnsureBranchAccess(branchId.Value);
        else if (!_currentUser.HasCompanyWideBranchAccess)
            throw new ValidationException("Your access is limited to specific branches or cost centers -- pass a branchId, costCenterId, or jobId filter.");

        var query = new EquipmentMovementListQuery(equipmentId, branchId, costCenterId, jobId, movementType, fromDate, toDate);
        return Ok(await _equipmentService.ListMovementsAsync(query, ct));
    }

    // ---- Movements ----
    // Same cost-center-aware access pattern as Materials: a job-scoped
    // request only carries a JobId, so the controller resolves the job
    // first and checks access on its actual branch/cost-center.

    [HttpPost("store-in")]
    [Authorize(Policy = "Permission:EQUIPMENT_POST")]
    public async Task<ActionResult<EquipmentMovementResponse>> StoreIn(EquipmentStoreInRequest request, CancellationToken ct)
    {
        // The store is branch-level (no cost center), same reasoning as
        // material purchases into central inventory.
        _currentUser.EnsureBranchAccess(request.BranchId);
        return Ok(await _equipmentService.StoreInAsync(request, _currentUser.UserId, ct));
    }

    [HttpPost("issue")]
    [Authorize(Policy = "Permission:EQUIPMENT_POST")]
    public async Task<IActionResult> IssueToJob(EquipmentIssueToJobRequest request, CancellationToken ct)
    {
        await EnsureJobCostCenterAccessAsync(request.JobId, ct);
        var (outTxn, inTxn) = await _equipmentService.IssueToJobAsync(request, _currentUser.UserId, ct);
        return Ok(new { Out = outTxn, In = inTxn });
    }

    [HttpPost("return")]
    [Authorize(Policy = "Permission:EQUIPMENT_POST")]
    public async Task<IActionResult> ReturnToStore(EquipmentReturnToStoreRequest request, CancellationToken ct)
    {
        await EnsureJobCostCenterAccessAsync(request.JobId, ct);
        var (outTxn, inTxn) = await _equipmentService.ReturnToStoreAsync(request, _currentUser.UserId, ct);
        return Ok(new { Out = outTxn, In = inTxn });
    }

    [HttpPost("transfer")]
    [Authorize(Policy = "Permission:EQUIPMENT_POST")]
    public async Task<IActionResult> TransferBetweenJobs(EquipmentTransferBetweenJobsRequest request, CancellationToken ct)
    {
        await EnsureJobCostCenterAccessAsync(request.FromJobId, ct);
        await EnsureJobCostCenterAccessAsync(request.ToJobId, ct);
        var (outTxn, inTxn) = await _equipmentService.TransferBetweenJobsAsync(request, _currentUser.UserId, ct);
        return Ok(new { Out = outTxn, In = inTxn });
    }

    private async Task EnsureJobCostCenterAccessAsync(int jobId, CancellationToken ct)
    {
        var job = await _jobService.GetAsync(jobId, ct);
        _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
    }
}
