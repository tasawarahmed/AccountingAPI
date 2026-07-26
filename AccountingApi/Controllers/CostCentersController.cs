using AccountingApi.Common;
using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/cost-centers")]
[Authorize]
public class CostCentersController : ControllerBase
{
    private readonly ICostCenterService _costCenterService;
    private readonly ICurrentUser _currentUser;

    public CostCentersController(ICostCenterService costCenterService, ICurrentUser currentUser)
    {
        _costCenterService = costCenterService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<CostCenterResponse>>> List([FromQuery] int? branchId, CancellationToken ct)
    {
        if (branchId is not null)
            _currentUser.EnsureBranchAccess(branchId.Value);
        else if (!_currentUser.HasCompanyWideBranchAccess)
            throw new ValidationException("Your access is limited to specific branches or cost centers -- pass a branchId filter.");

        return Ok(await _costCenterService.ListAsync(branchId, ct));
    }

    [HttpGet("{costCenterId:int}")]
    public async Task<ActionResult<CostCenterResponse>> Get(int costCenterId, CancellationToken ct)
    {
        var costCenter = await _costCenterService.GetAsync(costCenterId, ct);
        _currentUser.EnsureCostCenterAccess(costCenter.BranchId, costCenter.CostCenterId);
        return Ok(costCenter);
    }

    [HttpPost]
    [Authorize(Policy = "Permission:COSTCENTER_MANAGE")]
    public async Task<ActionResult<CostCenterResponse>> Create(CostCenterCreateRequest request, CancellationToken ct)
    {
        var created = await _costCenterService.CreateAsync(request, ct);
        return CreatedAtAction(nameof(Get), new { costCenterId = created.CostCenterId }, created);
    }

    [HttpPut("{costCenterId:int}")]
    [Authorize(Policy = "Permission:COSTCENTER_MANAGE")]
    public async Task<ActionResult<CostCenterResponse>> Update(int costCenterId, CostCenterUpdateRequest request, CancellationToken ct)
        => Ok(await _costCenterService.UpdateAsync(costCenterId, request, ct));
}
