namespace AccountingApi.Dtos;

// ---------------- Ledger (any level: business / branch / cost center / job) ----------------

public record LedgerLineItem(int JournalEntryId, DateOnly EntryDate, string EntryNo, string? Description,
    decimal Debit, decimal Credit, decimal RunningBalance);

public record LedgerResponse(int AccountId, string AccountCode, string AccountName, int? BranchId,
    int? CostCenterId, int? JobId, int? PeriodId, DateOnly? AsOfDate, decimal OpeningBalance,
    IReadOnlyList<LedgerLineItem> Lines, decimal ClosingBalance);

// ---------------- Trial Balance (business level only) ----------------
// A cost center or branch doesn't hold its own cash/capital/liabilities in
// this model -- Head Office does -- so a trial balance (which lists every
// account, including balance-sheet accounts) is only meaningful company-wide.

public record TrialBalanceRow(int AccountId, string AccountCode, string AccountName, string AccountTypeName,
    decimal Debit, decimal Credit);

public record TrialBalanceResponse(DateOnly AsOfDate, IReadOnlyList<TrialBalanceRow> Rows,
    decimal TotalDebit, decimal TotalCredit);

// ---------------- Profit & Loss (business level only) ----------------

public record ProfitAndLossRow(int AccountId, string AccountName, decimal Amount);

public record ProfitAndLossResponse(DateOnly FromDate, DateOnly ToDate, IReadOnlyList<ProfitAndLossRow> Revenues,
    decimal TotalRevenue, IReadOnlyList<ProfitAndLossRow> Expenses, decimal TotalExpense, decimal NetProfitOrLoss);

// ---------------- Balance Sheet (business level only) ----------------

public record BalanceSheetRow(int AccountId, string AccountName, decimal Amount);

public record BalanceSheetResponse(DateOnly AsOfDate, IReadOnlyList<BalanceSheetRow> Assets,
    decimal TotalAssets, IReadOnlyList<BalanceSheetRow> Liabilities, decimal TotalLiabilities,
    IReadOnlyList<BalanceSheetRow> Equity, decimal TotalEquity);

// ---------------- Expense & Receipt Statement (branch / cost center / job / business) ----------------
// The Branch- and Cost-Center-level equivalent of a P&L: revenue/receipts
// recognized against expenses incurred for that unit over a date range, with
// no implication that the unit holds its own balance-sheet accounts.

public record ExpenseReceiptRow(int AccountId, string AccountName, decimal Amount);

public record ExpenseReceiptStatementResponse(int? BranchId, int? CostCenterId, int? JobId,
    DateOnly FromDate, DateOnly ToDate, IReadOnlyList<ExpenseReceiptRow> Receipts, decimal TotalReceipts,
    IReadOnlyList<ExpenseReceiptRow> Expenses, decimal TotalExpenses, decimal Net);

// ---------------- Job Cost Sheet ----------------

public record JobCostSheetLine(int AccountId, string AccountName, decimal Amount);

public record JobCostSheetResponse(int JobId, string JobCode, string JobName, int BranchId, string BranchName,
    int CostCenterId, string CostCenterName, string ClientName, decimal ContractAmount, string Status,
    IReadOnlyList<JobCostSheetLine> CostBreakdown, decimal TotalCost, decimal TotalAdvanceReceived,
    decimal ContractBalanceReceivable, decimal? ClosedProfitOrLoss, decimal ProvisionalMarginIfClosedToday);
