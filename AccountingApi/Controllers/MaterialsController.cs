using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/materials")]
[Authorize]
public class MaterialsController : ControllerBase
{
    private readonly IMaterialService _materialService;
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public MaterialsController(IMaterialService materialService, IJobService jobService, ICurrentUser currentUser)
    {
        _materialService = materialService;
        _jobService = jobService;
        _currentUser = currentUser;
    }

    // ---- Masters ----

    [HttpGet("units-of-measure")]
    public async Task<ActionResult<IReadOnlyList<UnitOfMeasureResponse>>> ListUnitsOfMeasure(CancellationToken ct)
        => Ok(await _materialService.ListUnitsOfMeasureAsync(ct));

    [HttpGet("items")]
    public async Task<ActionResult<IReadOnlyList<ItemResponse>>> ListItems(CancellationToken ct)
        => Ok(await _materialService.ListItemsAsync(ct));

    [HttpPost("items")]
    [Authorize(Policy = "Permission:MATERIAL_MANAGE")]
    public async Task<ActionResult<ItemResponse>> CreateItem(ItemCreateRequest request, CancellationToken ct)
        => Ok(await _materialService.CreateItemAsync(request, ct));

    [HttpGet("items/{itemId:int}/stock")]
    public async Task<ActionResult<IReadOnlyList<ItemStockBalance>>> GetStock(int itemId, CancellationToken ct)
        => Ok(await _materialService.GetStockBalanceAsync(itemId, ct));

    // ---- Movements ----
    // Each job-scoped request only carries a JobId, not a BranchId/CostCenterId,
    // so the controller resolves the job first and checks cost-center-aware
    // access on it -- otherwise a user scoped to just one cost center could
    // act on a job outside their access simply by knowing its id, or would be
    // wrongly blocked despite legitimately having access to that job's own
    // cost center (even without broader branch access).

    [HttpPost("purchase")]
    [Authorize(Policy = "Permission:MATERIAL_POST")]
    public async Task<ActionResult<MaterialTransactionResponse>> Purchase(MaterialPurchaseRequest request, CancellationToken ct)
    {
        // Central inventory is branch-level (no cost center), so this needs
        // at least branch-wide access -- a cost-center-scoped user can't post
        // to shared inventory, only to their own cost center's costs.
        _currentUser.EnsureBranchAccess(request.BranchId);
        return Ok(await _materialService.PurchaseAsync(request, _currentUser.UserId, ct));
    }

    [HttpPost("direct-purchase")]
    [Authorize(Policy = "Permission:MATERIAL_POST")]
    public async Task<ActionResult<MaterialTransactionResponse>> DirectPurchaseForJob(MaterialDirectPurchaseForJobRequest request, CancellationToken ct)
    {
        await EnsureJobCostCenterAccessAsync(request.JobId, ct);
        return Ok(await _materialService.DirectPurchaseForJobAsync(request, _currentUser.UserId, ct));
    }

    [HttpPost("issue")]
    [Authorize(Policy = "Permission:MATERIAL_POST")]
    public async Task<IActionResult> IssueToJob(MaterialIssueToJobRequest request, CancellationToken ct)
    {
        await EnsureJobCostCenterAccessAsync(request.JobId, ct);
        var (outTxn, inTxn) = await _materialService.IssueToJobAsync(request, _currentUser.UserId, ct);
        return Ok(new { Out = outTxn, In = inTxn });
    }

    [HttpPost("return")]
    [Authorize(Policy = "Permission:MATERIAL_POST")]
    public async Task<IActionResult> ReturnFromJob(MaterialReturnFromJobRequest request, CancellationToken ct)
    {
        await EnsureJobCostCenterAccessAsync(request.JobId, ct);
        var (outTxn, inTxn) = await _materialService.ReturnFromJobAsync(request, _currentUser.UserId, ct);
        return Ok(new { Out = outTxn, In = inTxn });
    }

    [HttpPost("transfer")]
    [Authorize(Policy = "Permission:MATERIAL_POST")]
    public async Task<IActionResult> TransferBetweenJobs(MaterialTransferBetweenJobsRequest request, CancellationToken ct)
    {
        // Value moves out of one job's cost center and into another's -- require access to both.
        await EnsureJobCostCenterAccessAsync(request.FromJobId, ct);
        await EnsureJobCostCenterAccessAsync(request.ToJobId, ct);
        var (outTxn, inTxn) = await _materialService.TransferBetweenJobsAsync(request, _currentUser.UserId, ct);
        return Ok(new { Out = outTxn, In = inTxn });
    }

    private async Task EnsureJobCostCenterAccessAsync(int jobId, CancellationToken ct)
    {
        var job = await _jobService.GetAsync(jobId, ct);
        _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
    }
}
