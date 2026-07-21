namespace AccountingApi.Dtos;

public record JournalEntryLineRequest(
    int AccountId,
    int? BranchId,   // null = inherit the entry header's branch
    int? CostCenterId, // null = unattributed at cost-center level (or auto-derived from JobId if set)
    int? JobId,
    int? PartyId,
    decimal DebitAmount,
    decimal CreditAmount,
    string? Description
);

public record JournalEntryCreateRequest(
    int BranchId,
    int PeriodId,
    int TransactionTypeId,
    DateOnly EntryDate,
    string? ReferenceNo,
    string? Narration,
    IReadOnlyList<JournalEntryLineRequest> Lines
);

public record JournalEntryLineResponse(
    int JournalEntryLineId,
    short LineNos,
    int AccountId,
    string AccountCode,
    string AccountName,
    int? BranchId,
    int? CostCenterId,
    string? CostCenterName,
    int? JobId,
    string? JobName,
    int? PartyId,
    string? PartyName,
    decimal DebitAmount,
    decimal CreditAmount,
    string? Description
);

public record JournalEntryResponse(
    int JournalEntryId,
    string EntryNo,
    int BranchId,
    int PeriodId,
    int TransactionTypeId,
    DateOnly EntryDate,
    string? ReferenceNo,
    string? Narration,
    string Status,
    int CreatedBy,
    DateTime CreatedAt,
    int? PostedBy,
    DateTime? PostedAt,
    int? ReversedEntryId,
    IReadOnlyList<JournalEntryLineResponse> Lines
);

public record JournalEntryListItem(
    int JournalEntryId,
    string EntryNo,
    int BranchId,
    DateOnly EntryDate,
    string Status,
    string TransactionTypeName,
    decimal TotalAmount,
    string? Narration
);

public record JournalEntryListQuery(int? BranchId, int? CostCenterId, int? JobId, int? PeriodId, string? Status, DateOnly? FromDate, DateOnly? ToDate);

/// <summary>
/// Transfers value between any two organizational units -- Head Office and a
/// Branch, a Cost Center, or a Job directly (skipping intermediate levels if
/// needed), or peer-to-peer. Posts a single 4-line entry using the Inter-Unit
/// Current Account on both sides, so each unit's own slice of the ledger
/// stays balanced on its own. For each side, set exactly one of
/// BranchId/CostCenterId/JobId -- whichever level that side is tagged at.
/// The server resolves the rest (a Job implies a Cost Center and Branch; a
/// Cost Center implies a Branch) -- no need to repeat them.
/// </summary>
public record InterUnitTransferRequest(
    int? FromBranchId, int? FromCostCenterId, int? FromJobId,
    int? ToBranchId, int? ToCostCenterId, int? ToJobId,
    decimal Amount, int PeriodId, DateOnly TransferDate, string? Narration
);
