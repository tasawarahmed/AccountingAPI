using AccountingApi.Common;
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
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public ChequesController(IChequeService chequeService, IJobService jobService, ICurrentUser currentUser)
    {
        _chequeService = chequeService;
        _jobService = jobService;
        _currentUser = currentUser;
    }

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<ChequeResponse>>> List(
        [FromQuery] string? direction, [FromQuery] string? status, [FromQuery] int? partyId, [FromQuery] int? bankAccountId,
        [FromQuery] int? branchId, [FromQuery] int? costCenterId, [FromQuery] int? jobId,
        [FromQuery] DateOnly? issueOrReceiveDateFrom, [FromQuery] DateOnly? issueOrReceiveDateTo,
        [FromQuery] DateOnly? bouncedDateFrom, [FromQuery] DateOnly? bouncedDateTo, CancellationToken ct)
    {
        if (costCenterId is not null)
            EnsureChequeAccess(branchId ?? 0, costCenterId);
        else if (jobId is not null)
        {
            var job = await _jobService.GetAsync(jobId.Value, ct);
            EnsureChequeAccess(job.BranchId, job.CostCenterId);
        }
        else if (branchId is not null)
            _currentUser.EnsureBranchAccess(branchId.Value);
        else if (!_currentUser.HasCompanyWideBranchAccess)
            throw new ValidationException("Your access is limited to specific branches or cost centers -- pass a branchId, costCenterId, or jobId filter.");

        var query = new ChequeListQuery(direction, status, partyId, bankAccountId, branchId, costCenterId, jobId,
            issueOrReceiveDateFrom, issueOrReceiveDateTo, bouncedDateFrom, bouncedDateTo);
        return Ok(await _chequeService.ListAsync(query, ct));
    }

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
