namespace AccountingApi.Dtos;

// ---------------- Chart of Accounts ----------------

public record AccountCreateRequest(string AccountCode, string AccountName, int AccountTypeId,
    int? ParentAccountId, bool IsControlAccount, bool AllowDirectPosting);

/// <summary>Partial update -- see BranchUpdateRequest (AdminDtos.cs) for the omitted-vs-null rule.</summary>
public record AccountUpdateRequest(string? AccountName, bool? IsControlAccount, bool? AllowDirectPosting, bool? IsActive);

public record AccountResponse(int AccountId, string AccountCode, string AccountName, int AccountTypeId,
    string AccountTypeName, string NormalBalance, int? ParentAccountId, bool IsControlAccount,
    bool AllowDirectPosting, bool IsActive);

public record AccountTypeResponse(int AccountTypeId, string TypeName, string NormalBalance, string ReportCategory);

// ---------------- Fiscal Years / Periods ----------------

public record FiscalYearCreateRequest(string YearName, DateOnly StartDate, DateOnly EndDate);

public record FiscalYearResponse(int FiscalYearId, string YearName, DateOnly StartDate, DateOnly EndDate, bool IsClosed);

public record PeriodCreateRequest(int FiscalYearId, string PeriodName, DateOnly StartDate, DateOnly EndDate);

public record PeriodResponse(int PeriodId, int FiscalYearId, string PeriodName, DateOnly StartDate,
    DateOnly EndDate, bool IsClosed, int? ClosedBy, DateTime? ClosedAt);

// ---------------- Jobs ----------------
// A job belongs to exactly one Cost Center, and transitively to that cost
// center's Branch -- so the caller supplies CostCenterId only; the server
// derives and stamps the branch itself.

public record JobCreateRequest(string JobCode, string JobName, int CostCenterId, int ClientId,
    decimal ContractAmount, DateOnly ContractStartDate, DateOnly? ContractEndDate);

public record JobResponse(int JobId, string JobCode, string JobName, int BranchId, string BranchName,
    int CostCenterId, string CostCenterName, int ClientId, string ClientName, decimal ContractAmount,
    DateOnly ContractStartDate, DateOnly? ContractEndDate, string Status, DateOnly? ClosedDate, int? ClosingEntryId);

/// <summary>
/// PeriodId is the accounting period the closing journal entry itself posts into
/// (must be open); everything else about the closing amounts is computed by the
/// server from accumulated WIP and the contract amount -- not supplied by the caller.
/// </summary>
public record JobCloseRequest(DateOnly ClosedDate, int PeriodId, string? Narration);
