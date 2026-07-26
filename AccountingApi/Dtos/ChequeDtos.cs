namespace AccountingApi.Dtos;

/// <summary>
/// Receiving a cheque debits Cheques in Hand and credits whichever account
/// the payment is actually against (e.g. Advance from Customer, or
/// Accounts Receivable if it's settling an existing balance) -- caller
/// specifies that account explicitly via CreditAccountId. Bank is not
/// touched until the cheque clears.
/// </summary>
public record ChequeReceiveRequest(string ChequeNo, DateOnly ChequeDate, decimal Amount, string? DrawnOnBank,
    int PartyId, int? CostCenterId, int? JobId, int BranchId, int BankAccountId, int CreditAccountId, int PeriodId, string? Narration);

/// <summary>
/// Issuing a cheque debits whichever account the payment is for (e.g. an
/// expense, or Accounts Payable if settling a bill) and credits Cheques
/// Payable (Outstanding). Bank is not touched until the cheque clears.
/// </summary>
public record ChequeIssueRequest(string ChequeNo, DateOnly ChequeDate, decimal Amount,
    int PartyId, int? CostCenterId, int? JobId, int BranchId, int BankAccountId, int DebitAccountId, int PeriodId, string? Narration);

public record ChequeClearRequest(DateOnly ClearedDate, int PeriodId);

public record ChequeBounceRequest(DateOnly BouncedDate, int PeriodId, string? Reason);

public record ChequeResponse(int ChequeId, string ChequeNo, DateOnly ChequeDate, string Direction, decimal Amount,
    string? DrawnOnBank, int PartyId, string PartyName, int? CostCenterId, string? CostCenterName, int? JobId,
    string? JobName, int BranchId, int BankAccountId, string Status, DateOnly IssueOrReceiveDate,
    DateOnly? ClearedDate, DateOnly? BouncedDate, int InitialJournalEntryId, int? ClearingJournalEntryId);

/// <summary>
/// IssueOrReceiveDate and BouncedDate filter as ranges (From/To, either end
/// optional) rather than exact matches, matching every other date filter in
/// this API.
/// </summary>
public record ChequeListQuery(
    string? Direction, string? Status, int? PartyId, int? BankAccountId,
    int? BranchId, int? CostCenterId, int? JobId,
    DateOnly? IssueOrReceiveDateFrom, DateOnly? IssueOrReceiveDateTo,
    DateOnly? BouncedDateFrom, DateOnly? BouncedDateTo
);
