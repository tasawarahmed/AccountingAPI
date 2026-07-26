using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;

namespace AccountingApi.Services;

public interface IReportService
{
    Task<LedgerResponse> GetLedgerAsync(int accountId, int? branchId, int? costCenterId, int? jobId,
        int? periodId, DateOnly? asOfDate, CancellationToken ct = default);

    // Business/Head-Office level only -- a cost center or branch doesn't hold
    // its own cash/capital/liabilities in this model, so a trial balance or
    // balance sheet (which lists balance-sheet accounts) is only meaningful
    // company-wide. See ExpenseReceiptStatement for the branch/cost-center-
    // level equivalent of a P&L.
    Task<TrialBalanceResponse> GetTrialBalanceAsync(DateOnly asOfDate, CancellationToken ct = default);
    Task<ProfitAndLossResponse> GetProfitAndLossAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);
    Task<BalanceSheetResponse> GetBalanceSheetAsync(DateOnly asOfDate, CancellationToken ct = default);

    Task<ExpenseReceiptStatementResponse> GetExpenseReceiptStatementAsync(int? branchId, int? costCenterId, int? jobId,
        DateOnly fromDate, DateOnly toDate, CancellationToken ct = default);

    Task<JobCostSheetResponse> GetJobCostSheetAsync(int jobId, CancellationToken ct = default);
}

public class ReportService : IReportService
{
    private record AccountBasic(string AccountCode, string AccountName);
    private record LedgerRawLine(int JournalEntryId, DateOnly EntryDate, string EntryNo, string? Description, decimal Debit, decimal Credit);
    private record TrialBalanceRawRow(int AccountId, string AccountCode, string AccountName, string AccountTypeName, decimal TotalDebit, decimal TotalCredit);
    private record AccountAmountRawRow(int AccountId, string AccountName, string TypeName, decimal TotalDebit, decimal TotalCredit);

    // Every query below filters je.Status IN ('Posted', 'Reversed') -- not
    // just 'Posted'. An entry that was posted and has since been reversed
    // still counts for any as-of-date/date-range before its reversal took
    // effect (the reversal is its own later-dated entry with exactly
    // offsetting amounts, so once a report's window includes both, they
    // net to zero on their own). Filtering to only 'Posted' would silently
    // drop transactions that were genuinely in effect on a historical date.
    private const string PostedOrReversed = "je.Status IN ('Posted', 'Reversed')";

    private readonly IDbConnectionFactory _db;
    public ReportService(IDbConnectionFactory db) => _db = db;

    public async Task<LedgerResponse> GetLedgerAsync(int accountId, int? branchId, int? costCenterId, int? jobId,
        int? periodId, DateOnly? asOfDate, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var account = await conn.QuerySingleOrDefaultAsync<AccountBasic>(
            "SELECT AccountCode, AccountName FROM ChartOfAccounts WHERE AccountId = @accountId", new { accountId });
        if (account is null) throw NotFoundException.For("Account", accountId);

        DateOnly? periodStartDate = null;
        if (periodId is not null)
        {
            periodStartDate = await conn.QuerySingleOrDefaultAsync<DateOnly?>(
                "SELECT StartDate FROM AccountingPeriods WHERE PeriodId = @periodId", new { periodId });
            if (periodStartDate is null) throw NotFoundException.For("Period", periodId);
        }

        var openingBalance = periodStartDate is null
            ? 0m
            : await conn.QuerySingleAsync<decimal>(
                $@"SELECT ISNULL(SUM(jel.DebitAmount - jel.CreditAmount), 0)
                   FROM JournalEntryLines jel
                   JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
                   WHERE jel.AccountId = @accountId AND {PostedOrReversed} AND je.EntryDate < @periodStartDate
                     AND (@branchId IS NULL OR COALESCE(jel.BranchId, je.BranchId) = @branchId)
                     AND (@costCenterId IS NULL OR jel.CostCenterId = @costCenterId)
                     AND (@jobId IS NULL OR jel.JobId = @jobId)",
                new { accountId, periodStartDate, branchId, costCenterId, jobId });

        var rawLines = await conn.QueryAsync<LedgerRawLine>(
            $@"SELECT je.JournalEntryId, je.EntryDate, je.EntryNo, jel.Description, jel.DebitAmount AS Debit, jel.CreditAmount AS Credit
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               WHERE jel.AccountId = @accountId AND {PostedOrReversed}
                 AND (@branchId IS NULL OR COALESCE(jel.BranchId, je.BranchId) = @branchId)
                 AND (@costCenterId IS NULL OR jel.CostCenterId = @costCenterId)
                 AND (@jobId IS NULL OR jel.JobId = @jobId)
                 AND (@periodId IS NULL OR je.PeriodId = @periodId)
                 AND (@asOfDate IS NULL OR je.EntryDate <= @asOfDate)
               ORDER BY je.EntryDate, je.JournalEntryId, jel.LineNos",
            new { accountId, branchId, costCenterId, jobId, periodId, asOfDate });

        var running = openingBalance;
        var lines = new List<LedgerLineItem>();
        foreach (var l in rawLines)
        {
            running += l.Debit - l.Credit;
            lines.Add(new LedgerLineItem(l.JournalEntryId, l.EntryDate, l.EntryNo, l.Description, l.Debit, l.Credit, running));
        }

        return new LedgerResponse(accountId, account.AccountCode, account.AccountName, branchId, costCenterId, jobId,
            periodId, asOfDate, openingBalance, lines, running);
    }

    public async Task<TrialBalanceResponse> GetTrialBalanceAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var raw = await conn.QueryAsync<TrialBalanceRawRow>(
            $@"SELECT a.AccountId, a.AccountCode, a.AccountName, t.TypeName AS AccountTypeName,
                      SUM(jel.DebitAmount) AS TotalDebit, SUM(jel.CreditAmount) AS TotalCredit
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
               JOIN AccountTypes t ON t.AccountTypeId = a.AccountTypeId
               WHERE {PostedOrReversed} AND je.EntryDate <= @asOfDate
               GROUP BY a.AccountId, a.AccountCode, a.AccountName, t.TypeName
               HAVING SUM(jel.DebitAmount) <> SUM(jel.CreditAmount)
               ORDER BY a.AccountCode",
            new { asOfDate });

        var rows = raw.Select(r =>
        {
            var net = r.TotalDebit - r.TotalCredit;
            return new TrialBalanceRow(r.AccountId, r.AccountCode, r.AccountName, r.AccountTypeName,
                Debit: net > 0 ? net : 0, Credit: net < 0 ? -net : 0);
        }).ToList();

        return new TrialBalanceResponse(asOfDate, rows, rows.Sum(r => r.Debit), rows.Sum(r => r.Credit));
    }

    public async Task<ProfitAndLossResponse> GetProfitAndLossAsync(DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        if (toDate < fromDate) throw new ValidationException("toDate must be on or after fromDate.");
        using var conn = await _db.OpenConnectionAsync(ct);

        var raw = await conn.QueryAsync<AccountAmountRawRow>(
            $@"SELECT a.AccountId, a.AccountName, t.TypeName,
                      SUM(jel.DebitAmount) AS TotalDebit, SUM(jel.CreditAmount) AS TotalCredit
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
               JOIN AccountTypes t ON t.AccountTypeId = a.AccountTypeId
               WHERE {PostedOrReversed} AND t.TypeName IN ('Revenue', 'Expense')
                 AND je.EntryDate BETWEEN @fromDate AND @toDate
               GROUP BY a.AccountId, a.AccountName, t.TypeName
               HAVING SUM(jel.DebitAmount) <> SUM(jel.CreditAmount)",
            new { fromDate, toDate });

        var revenues = raw.Where(r => r.TypeName == "Revenue")
            .Select(r => new ProfitAndLossRow(r.AccountId, r.AccountName, r.TotalCredit - r.TotalDebit)).ToList();
        var expenses = raw.Where(r => r.TypeName == "Expense")
            .Select(r => new ProfitAndLossRow(r.AccountId, r.AccountName, r.TotalDebit - r.TotalCredit)).ToList();

        var totalRevenue = revenues.Sum(r => r.Amount);
        var totalExpense = expenses.Sum(r => r.Amount);

        return new ProfitAndLossResponse(fromDate, toDate, revenues, totalRevenue, expenses, totalExpense, totalRevenue - totalExpense);
    }

    public async Task<BalanceSheetResponse> GetBalanceSheetAsync(DateOnly asOfDate, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var raw = await conn.QueryAsync<AccountAmountRawRow>(
            $@"SELECT a.AccountId, a.AccountName, t.TypeName,
                      SUM(jel.DebitAmount) AS TotalDebit, SUM(jel.CreditAmount) AS TotalCredit
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
               JOIN AccountTypes t ON t.AccountTypeId = a.AccountTypeId
               WHERE {PostedOrReversed} AND je.EntryDate <= @asOfDate AND t.TypeName IN ('Asset', 'Liability', 'Equity', 'Revenue', 'Expense')
               GROUP BY a.AccountId, a.AccountName, t.TypeName
               HAVING SUM(jel.DebitAmount) <> SUM(jel.CreditAmount)",
            new { asOfDate });

        var assets = raw.Where(r => r.TypeName == "Asset")
            .Select(r => new BalanceSheetRow(r.AccountId, r.AccountName, r.TotalDebit - r.TotalCredit)).ToList();
        var liabilities = raw.Where(r => r.TypeName == "Liability")
            .Select(r => new BalanceSheetRow(r.AccountId, r.AccountName, r.TotalCredit - r.TotalDebit)).ToList();
        var equity = raw.Where(r => r.TypeName == "Equity")
            .Select(r => new BalanceSheetRow(r.AccountId, r.AccountName, r.TotalCredit - r.TotalDebit)).ToList();

        // Revenue and Expense accounts aren't balance-sheet accounts, but their
        // net (accumulated profit/loss since inception) has to land *somewhere*
        // in Equity, or Assets = Liabilities + Equity never holds once anything
        // has ever posted to P&L. This system never posts a formal "closing
        // entry" (see Section 5 of the design doc) -- it's a computed plug,
        // recalculated fresh every time, not a stored/posted balance.
        var totalRevenue = raw.Where(r => r.TypeName == "Revenue").Sum(r => r.TotalCredit - r.TotalDebit);
        var totalExpense = raw.Where(r => r.TypeName == "Expense").Sum(r => r.TotalDebit - r.TotalCredit);
        var netIncome = totalRevenue - totalExpense;
        if (netIncome != 0)
            equity = equity.Append(new BalanceSheetRow(0, "Retained Earnings (net income to date)", netIncome)).ToList();

        return new BalanceSheetResponse(asOfDate,
            assets, assets.Sum(r => r.Amount),
            liabilities, liabilities.Sum(r => r.Amount),
            equity, equity.Sum(r => r.Amount));
    }

    /// <summary>
    /// The Branch/Cost-Center/Job-level equivalent of a P&L: revenue and
    /// expense accounts recognized against that unit over a date range, with
    /// no implication that the unit holds its own balance-sheet accounts.
    /// Pass none of branchId/costCenterId/jobId for the business-wide view.
    /// </summary>
    public async Task<ExpenseReceiptStatementResponse> GetExpenseReceiptStatementAsync(int? branchId, int? costCenterId,
        int? jobId, DateOnly fromDate, DateOnly toDate, CancellationToken ct = default)
    {
        if (toDate < fromDate) throw new ValidationException("toDate must be on or after fromDate.");
        using var conn = await _db.OpenConnectionAsync(ct);

        var raw = await conn.QueryAsync<AccountAmountRawRow>(
            $@"SELECT a.AccountId, a.AccountName, t.TypeName,
                      SUM(jel.DebitAmount) AS TotalDebit, SUM(jel.CreditAmount) AS TotalCredit
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
               JOIN AccountTypes t ON t.AccountTypeId = a.AccountTypeId
               WHERE {PostedOrReversed} AND t.TypeName IN ('Revenue', 'Expense')
                 AND je.EntryDate BETWEEN @fromDate AND @toDate
                 AND (@branchId IS NULL OR COALESCE(jel.BranchId, je.BranchId) = @branchId)
                 AND (@costCenterId IS NULL OR jel.CostCenterId = @costCenterId)
                 AND (@jobId IS NULL OR jel.JobId = @jobId)
               GROUP BY a.AccountId, a.AccountName, t.TypeName
               HAVING SUM(jel.DebitAmount) <> SUM(jel.CreditAmount)",
            new { branchId, costCenterId, jobId, fromDate, toDate });

        var receipts = raw.Where(r => r.TypeName == "Revenue")
            .Select(r => new ExpenseReceiptRow(r.AccountId, r.AccountName, r.TotalCredit - r.TotalDebit)).ToList();
        var expenses = raw.Where(r => r.TypeName == "Expense")
            .Select(r => new ExpenseReceiptRow(r.AccountId, r.AccountName, r.TotalDebit - r.TotalCredit)).ToList();

        var totalReceipts = receipts.Sum(r => r.Amount);
        var totalExpenses = expenses.Sum(r => r.Amount);

        return new ExpenseReceiptStatementResponse(branchId, costCenterId, jobId, fromDate, toDate,
            receipts, totalReceipts, expenses, totalExpenses, totalReceipts - totalExpenses);
    }

    /// <summary>
    /// Known simplification: materials, labor, and other charges all post to
    /// the same Work in Progress account (tagged by JobId only), so the
    /// breakdown here is by GL account, not by cost category. Splitting
    /// "materials vs labor vs other" would need separate WIP sub-accounts or
    /// a cost-category dimension -- a reasonable future enhancement, not
    /// implemented here.
    /// </summary>
    public async Task<JobCostSheetResponse> GetJobCostSheetAsync(int jobId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var job = await conn.QuerySingleOrDefaultAsync<Job>("SELECT * FROM Jobs WHERE JobId = @jobId", new { jobId });
        if (job is null) throw NotFoundException.For("Job", jobId);

        var branchName = await conn.QuerySingleAsync<string>("SELECT BranchName FROM Branches WHERE BranchId = @BranchId", job);
        var costCenterName = await conn.QuerySingleAsync<string>("SELECT CostCenterName FROM CostCenters WHERE CostCenterId = @CostCenterId", job);
        var clientName = await conn.QuerySingleAsync<string>("SELECT PartyName FROM Parties WHERE PartyId = @ClientId", job);

        var wipAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1500");
        var advanceAccountId = await JobService.GetAccountIdByCodeAsync(conn, "2100");
        var costAccountId = await JobService.GetAccountIdByCodeAsync(conn, "5100");

        var breakdown = (await conn.QueryAsync<JobCostSheetLine>(
            $@"SELECT jel.AccountId, a.AccountName, SUM(jel.DebitAmount - jel.CreditAmount) AS Amount
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
               WHERE jel.JobId = @jobId AND {PostedOrReversed} AND jel.AccountId IN (@wipAccountId, @costAccountId)
               GROUP BY jel.AccountId, a.AccountName
               HAVING SUM(jel.DebitAmount - jel.CreditAmount) <> 0",
            new { jobId, wipAccountId, costAccountId })).ToList();

        var totalCost = breakdown.Sum(b => b.Amount);

        var totalAdvance = await conn.QuerySingleAsync<decimal>(
            $@"SELECT ISNULL(SUM(jel.CreditAmount - jel.DebitAmount), 0)
               FROM JournalEntryLines jel
               JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
               WHERE jel.AccountId = @advanceAccountId AND jel.JobId = @jobId AND {PostedOrReversed}",
            new { advanceAccountId, jobId });

        var receivable = job.ContractAmount - totalAdvance;

        decimal? closedProfitOrLoss = null;
        if (job.Status == "Closed")
        {
            var recognizedRevenue = await conn.QuerySingleAsync<decimal>(
                $@"SELECT ISNULL(SUM(jel.CreditAmount - jel.DebitAmount), 0)
                   FROM JournalEntryLines jel
                   JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
                   JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
                   WHERE a.AccountCode = '4100' AND jel.JobId = @jobId AND {PostedOrReversed}",
                new { jobId });
            var recognizedCost = await conn.QuerySingleAsync<decimal>(
                $@"SELECT ISNULL(SUM(jel.DebitAmount - jel.CreditAmount), 0)
                   FROM JournalEntryLines jel
                   JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
                   JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
                   WHERE a.AccountCode = '5100' AND jel.JobId = @jobId AND {PostedOrReversed}",
                new { jobId });
            closedProfitOrLoss = recognizedRevenue - recognizedCost;
        }

        var provisionalMargin = job.ContractAmount - totalCost;

        return new JobCostSheetResponse(job.JobId, job.JobCode, job.JobName, job.BranchId, branchName,
            job.CostCenterId, costCenterName, clientName, job.ContractAmount, job.Status,
            breakdown, totalCost, totalAdvance, receivable, closedProfitOrLoss, provisionalMargin);
    }
}
