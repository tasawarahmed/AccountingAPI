using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/cheques")]
[Authorize]
public class ChequesController : ControllerBase
{
    private readonly IChequeService _chequeService;
    private readonly ICurrentUser _currentUser;

    public ChequesController(IChequeService chequeService, ICurrentUser currentUser)
    {
        _chequeService = chequeService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ChequeResponse>>> List(
        [FromQuery] string? direction, [FromQuery] string? status, CancellationToken ct)
        => Ok(await _chequeService.ListAsync(direction, status, ct));

    [HttpGet("{chequeId:int}")]
    public async Task<ActionResult<ChequeResponse>> Get(int chequeId, CancellationToken ct)
    {
        var cheque = await _chequeService.GetAsync(chequeId, ct);
        EnsureChequeAccess(cheque.BranchId, cheque.CostCenterId);
        return Ok(cheque);
    }

    [HttpPost("receive")]
    [Authorize(Policy = "Permission:CHEQUE_MANAGE")]
    public async Task<ActionResult<ChequeResponse>> Receive(ChequeReceiveRequest request, CancellationToken ct)
    {
        EnsureChequeAccess(request.BranchId, request.CostCenterId);
        var created = await _chequeService.ReceiveAsync(request, _currentUser.UserId, ct);
        return CreatedAtAction(nameof(Get), new { chequeId = created.ChequeId }, created);
    }

    [HttpPost("issue")]
    [Authorize(Policy = "Permission:CHEQUE_MANAGE")]
    public async Task<ActionResult<ChequeResponse>> Issue(ChequeIssueRequest request, CancellationToken ct)
    {
        EnsureChequeAccess(request.BranchId, request.CostCenterId);
        var created = await _chequeService.IssueAsync(request, _currentUser.UserId, ct);
        return CreatedAtAction(nameof(Get), new { chequeId = created.ChequeId }, created);
    }

    [HttpPost("{chequeId:int}/clear")]
    [Authorize(Policy = "Permission:CHEQUE_MANAGE")]
    public async Task<ActionResult<ChequeResponse>> Clear(int chequeId, ChequeClearRequest request, CancellationToken ct)
    {
        var existing = await _chequeService.GetAsync(chequeId, ct);
        EnsureChequeAccess(existing.BranchId, existing.CostCenterId);
        return Ok(await _chequeService.ClearAsync(chequeId, request, _currentUser.UserId, ct));
    }

    [HttpPost("{chequeId:int}/bounce")]
    [Authorize(Policy = "Permission:CHEQUE_MANAGE")]
    public async Task<ActionResult<ChequeResponse>> Bounce(int chequeId, ChequeBounceRequest request, CancellationToken ct)
    {
        var existing = await _chequeService.GetAsync(chequeId, ct);
        EnsureChequeAccess(existing.BranchId, existing.CostCenterId);
        return Ok(await _chequeService.BounceAsync(chequeId, request, _currentUser.UserId, ct));
    }

    // A cheque not tagged to a specific cost center is a branch-level record
    // (e.g. general banking), so it needs branch-wide access; one tagged to a
    // cost center can be handled by a user scoped to just that cost center.
    private void EnsureChequeAccess(int branchId, int? costCenterId)
    {
        if (costCenterId is not null)
            _currentUser.EnsureCostCenterAccess(branchId, costCenterId.Value);
        else
            _currentUser.EnsureBranchAccess(branchId);
    }
}
