using AccountingApi.Common;
using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/inter-unit-transfers")]
[Authorize]
public class InterUnitTransferController : ControllerBase
{
    private readonly IInterUnitTransferService _interUnitTransferService;
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public InterUnitTransferController(IInterUnitTransferService interUnitTransferService, IJobService jobService, ICurrentUser currentUser)
    {
        _interUnitTransferService = interUnitTransferService;
        _jobService = jobService;
        _currentUser = currentUser;
    }

    /// <summary>
    /// Moves cash between Head Office and a Branch, a Cost Center, or a Job
    /// directly (or peer-to-peer). A company-wide user can move value
    /// between any two units; anyone else needs access to BOTH sides --
    /// otherwise this endpoint could be used to read into, or drain funds
    /// from, a unit the caller has no visibility into at all.
    /// </summary>
    [HttpPost]
    [Authorize(Policy = "Permission:INTERUNIT_POST")]
    public async Task<ActionResult<JournalEntryResponse>> Transfer(InterUnitTransferRequest request, CancellationToken ct)
    {
        if (!_currentUser.HasCompanyWideBranchAccess)
        {
            await EnsureSideAccessAsync(request.FromBranchId, request.FromCostCenterId, request.FromJobId, ct);
            await EnsureSideAccessAsync(request.ToBranchId, request.ToCostCenterId, request.ToJobId, ct);
        }

        var result = await _interUnitTransferService.TransferAsync(request, _currentUser.UserId, ct);
        return Ok(result);
    }

    private async Task EnsureSideAccessAsync(int? branchId, int? costCenterId, int? jobId, CancellationToken ct)
    {
        if (jobId is not null)
        {
            var job = await _jobService.GetAsync(jobId.Value, ct);
            _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        }
        else if (costCenterId is not null)
        {
            // branchId is intentionally not required alongside costCenterId in
            // the request DTO -- the service resolves it -- so pass a
            // sentinel here; EnsureCostCenterAccess still falls through
            // correctly to the cost-center-specific check either way.
            _currentUser.EnsureCostCenterAccess(branchId ?? 0, costCenterId.Value);
        }
        else if (branchId is not null)
        {
            _currentUser.EnsureBranchAccess(branchId.Value);
        }
        else
        {
            throw new ValidationException("Each side must specify exactly one of BranchId, CostCenterId, or JobId.");
        }
    }
}
