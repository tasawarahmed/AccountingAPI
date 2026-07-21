using AccountingApi.Common;
using AccountingApi.Dtos;
using AccountingApi.Security;
using AccountingApi.Services;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;

namespace AccountingApi.Controllers;

[ApiController]
[Route("api/reports")]
[Authorize(Policy = "Permission:REPORT_VIEW")]
public class ReportsController : ControllerBase
{
    private readonly IReportService _reportService;
    private readonly IJobService _jobService;
    private readonly ICurrentUser _currentUser;

    public ReportsController(IReportService reportService, IJobService jobService, ICurrentUser currentUser)
    {
        _reportService = reportService;
        _jobService = jobService;
        _currentUser = currentUser;
    }

    // ---- Any level: Business / Branch / Cost Center / Job ----

    [HttpGet("ledger/{accountId:int}")]
    public async Task<ActionResult<LedgerResponse>> GetLedger(int accountId, [FromQuery] int? branchId,
        [FromQuery] int? costCenterId, [FromQuery] int? jobId, [FromQuery] int? periodId,
        [FromQuery] DateOnly? asOfDate, CancellationToken ct)
    {
        await EnsureScopeAccessAsync(branchId, costCenterId, jobId, ct);
        return Ok(await _reportService.GetLedgerAsync(accountId, branchId, costCenterId, jobId, periodId, asOfDate, ct));
    }

    [HttpGet("expense-receipt-statement")]
    public async Task<ActionResult<ExpenseReceiptStatementResponse>> GetExpenseReceiptStatement(
        [FromQuery] int? branchId, [FromQuery] int? costCenterId, [FromQuery] int? jobId,
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
    {
        await EnsureScopeAccessAsync(branchId, costCenterId, jobId, ct);
        return Ok(await _reportService.GetExpenseReceiptStatementAsync(branchId, costCenterId, jobId, fromDate, toDate, ct));
    }

    [HttpGet("job-cost-sheet/{jobId:int}")]
    public async Task<ActionResult<JobCostSheetResponse>> GetJobCostSheet(int jobId, CancellationToken ct)
    {
        var job = await _jobService.GetAsync(jobId, ct);
        _currentUser.EnsureCostCenterAccess(job.BranchId, job.CostCenterId);
        return Ok(await _reportService.GetJobCostSheetAsync(jobId, ct));
    }

    // ---- Business / Head-Office level only ----
    // A cost center or branch doesn't hold its own cash/capital/liabilities in
    // this model (Head Office does), so a trial balance or balance sheet --
    // which lists balance-sheet accounts -- is only meaningful company-wide.
    // These three require full company-wide access; there is no branch or
    // cost-center filter to fall back to.

    [HttpGet("trial-balance")]
    public async Task<ActionResult<TrialBalanceResponse>> GetTrialBalance([FromQuery] DateOnly asOfDate, CancellationToken ct)
    {
        EnsureCompanyWideAccess();
        return Ok(await _reportService.GetTrialBalanceAsync(asOfDate, ct));
    }

    [HttpGet("profit-and-loss")]
    public async Task<ActionResult<ProfitAndLossResponse>> GetProfitAndLoss(
        [FromQuery] DateOnly fromDate, [FromQuery] DateOnly toDate, CancellationToken ct)
    {
        EnsureCompanyWideAccess();
        return Ok(await _reportService.GetProfitAndLossAsync(fromDate, toDate, ct));
    }

    [HttpGet("balance-sheet")]
    public async Task<ActionResult<BalanceSheetResponse>> GetBalanceSheet([FromQuery] DateOnly? asOfDate, CancellationToken ct)
    {
        EnsureCompanyWideAccess();
        return Ok(await _reportService.GetBalanceSheetAsync(asOfDate ?? DateOnly.FromDateTime(DateTime.UtcNow), ct));
    }

    private void EnsureCompanyWideAccess()
    {
        if (!_currentUser.HasCompanyWideBranchAccess)
            throw new ForbiddenException("Trial balance, profit & loss, and balance sheet are company-wide reports and require company-wide access.");
    }

    private async Task EnsureScopeAccessAsync(int? branchId, int? costCenterId, int? jobId, CancellationToken ct)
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
    }
}
