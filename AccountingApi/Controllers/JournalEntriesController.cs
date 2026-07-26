using AccountingApi.Common;
using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/journal-entries")]
[Authorize]
public class JournalEntriesController : ControllerBase
{
    private readonly IJournalEntryService _journalEntryService;
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public JournalEntriesController(IJournalEntryService journalEntryService, IJobService jobService, ICurrentUser currentUser)
    {
        _journalEntryService = journalEntryService;
        _jobService = jobService;
        _currentUser = currentUser;
    }

    [HttpGet("transaction-types")]
    public async Task<ActionResult<IReadOnlyList<TransactionTypeResponse>>> ListTransactionTypes(CancellationToken ct)
        => Ok(await _journalEntryService.ListTransactionTypesAsync(ct));

    [HttpGet]
    public async Task<ActionResult<IReadOnlyList<JournalEntryListItem>>> List(
        [FromQuery] int? branchId, [FromQuery] int? costCenterId, [FromQuery] int? jobId, [FromQuery] int? periodId,
        [FromQuery] string? status, [FromQuery] DateOnly? fromDate, [FromQuery] DateOnly? toDate,
        [FromQuery] string? entryNo, [FromQuery] int? transactionTypeId, [FromQuery] int? createdBy, [FromQuery] int? postedBy,
        [FromQuery] DateTime? createdAtFrom, [FromQuery] DateTime? createdAtTo,
        [FromQuery] DateTime? postedAtFrom, [FromQuery] DateTime? postedAtTo, CancellationToken ct)
    {
        if (jobId is not null)
        {
            var job = await _jobService.GetAsync(jobId.Value, ct);
            _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        }
        else if (costCenterId is not null)
        {
            _currentUser.EnsureCostCenterAccess(branchId ?? 0, costCenterId.Value);
        }
        else if (branchId is not null)
        {
            _currentUser.EnsureBranchAccess(branchId.Value);
        }
        else if (!_currentUser.HasCompanyWideBranchAccess)
        {
            throw new ValidationException("Your access is limited to specific branches or cost centers -- pass a branchId, costCenterId, or jobId filter.");
        }

        var query = new JournalEntryListQuery(branchId, costCenterId, jobId, periodId, status, fromDate, toDate,
            entryNo, transactionTypeId, createdBy, postedBy, createdAtFrom, createdAtTo, postedAtFrom, postedAtTo);
        return Ok(await _journalEntryService.ListAsync(query, ct));
    }

    /// <summary>
    /// A flat, filterable view across every line of every entry -- for
    /// questions the header-level list can't answer directly, like "every
    /// line ever posted to this account for this cost center."
    /// </summary>
    [HttpGet("lines")]
    public async Task<ActionResult<IReadOnlyList<JournalEntryLineListItem>>> ListLines(
        [FromQuery] int? journalEntryId, [FromQuery] int? accountId, [FromQuery] int? branchId,
        [FromQuery] int? costCenterId, [FromQuery] int? jobId, [FromQuery] int? partyId, CancellationToken ct)
    {
        if (costCenterId is not null)
        {
            _currentUser.EnsureCostCenterAccess(branchId ?? 0, costCenterId.Value);
        }
        else if (jobId is not null)
        {
            var job = await _jobService.GetAsync(jobId.Value, ct);
            _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        }
        else if (branchId is not null)
        {
            _currentUser.EnsureBranchAccess(branchId.Value);
        }
        else if (journalEntryId is not null)
        {
            var entry = await _journalEntryService.GetAsync(journalEntryId.Value, ct);
            _currentUser.EnsureBranchAccess(entry.BranchId);
        }
        else if (!_currentUser.HasCompanyWideBranchAccess)
        {
            throw new ValidationException("Your access is limited to specific branches or cost centers -- pass a branchId, costCenterId, jobId, or journalEntryId filter.");
        }

        var query = new JournalEntryLineListQuery(journalEntryId, accountId, branchId, costCenterId, jobId, partyId);
        return Ok(await _journalEntryService.ListLinesAsync(query, ct));
    }

    [HttpGet("{journalEntryId:int}")]
    public async Task<ActionResult<JournalEntryResponse>> Get(int journalEntryId, CancellationToken ct)
    {
        var entry = await _journalEntryService.GetAsync(journalEntryId, ct);
        _currentUser.EnsureBranchAccess(entry.BranchId);
        return Ok(entry);
    }

    [HttpPost]
    [Authorize(Policy = "Permission:JOURNAL_CREATE")]
    public async Task<ActionResult<JournalEntryResponse>> CreateDraft(JournalEntryCreateRequest request, CancellationToken ct)
    {
        _currentUser.EnsureBranchAccess(request.BranchId);
        var created = await _journalEntryService.CreateDraftAsync(request, _currentUser.UserId, ct);
        return CreatedAtAction(nameof(Get), new { journalEntryId = created.JournalEntryId }, created);
    }

    [HttpPut("{journalEntryId:int}")]
    [Authorize(Policy = "Permission:JOURNAL_CREATE")]
    public async Task<ActionResult<JournalEntryResponse>> UpdateDraft(int journalEntryId, JournalEntryCreateRequest request, CancellationToken ct)
    {
        var existing = await _journalEntryService.GetAsync(journalEntryId, ct);
        _currentUser.EnsureBranchAccess(existing.BranchId);
        _currentUser.EnsureBranchAccess(request.BranchId);
        return Ok(await _journalEntryService.UpdateDraftAsync(journalEntryId, request, ct));
    }

    [HttpDelete("{journalEntryId:int}")]
    [Authorize(Policy = "Permission:JOURNAL_CREATE")]
    public async Task<IActionResult> VoidDraft(int journalEntryId, CancellationToken ct)
    {
        var existing = await _journalEntryService.GetAsync(journalEntryId, ct);
        _currentUser.EnsureBranchAccess(existing.BranchId);
        await _journalEntryService.VoidDraftAsync(journalEntryId, ct);
        return NoContent();
    }

    [HttpPost("{journalEntryId:int}/post")]
    [Authorize(Policy = "Permission:JOURNAL_POST")]
    public async Task<ActionResult<JournalEntryResponse>> Post(int journalEntryId, CancellationToken ct)
    {
        var existing = await _journalEntryService.GetAsync(journalEntryId, ct);
        _currentUser.EnsureBranchAccess(existing.BranchId);
        return Ok(await _journalEntryService.PostAsync(journalEntryId, _currentUser.UserId, ct));
    }

    [HttpPost("{journalEntryId:int}/reverse")]
    [Authorize(Policy = "Permission:JOURNAL_REVERSE")]
    public async Task<ActionResult<JournalEntryResponse>> Reverse(int journalEntryId, ReverseJournalEntryRequest request, CancellationToken ct)
    {
        var existing = await _journalEntryService.GetAsync(journalEntryId, ct);
        _currentUser.EnsureBranchAccess(existing.BranchId);
        return Ok(await _journalEntryService.ReverseAsync(journalEntryId, request, _currentUser.UserId, ct));
    }
}
