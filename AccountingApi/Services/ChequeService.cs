using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;

namespace AccountingApi.Services;

public interface IChequeService
{
    Task<IReadOnlyList<ChequeResponse>> ListAsync(ChequeListQuery query, CancellationToken ct = default);
    Task<ChequeResponse> GetAsync(int chequeId, CancellationToken ct = default);
    Task<ChequeResponse> ReceiveAsync(ChequeReceiveRequest request, int userId, CancellationToken ct = default);
    Task<ChequeResponse> IssueAsync(ChequeIssueRequest request, int userId, CancellationToken ct = default);
    Task<ChequeResponse> ClearAsync(int chequeId, ChequeClearRequest request, int userId, CancellationToken ct = default);
    Task<ChequeResponse> BounceAsync(int chequeId, ChequeBounceRequest request, int userId, CancellationToken ct = default);
}

public class ChequeService : IChequeService
{
    private readonly IDbConnectionFactory _db;
    private readonly IJournalEntryService _journalEntryService;

    public ChequeService(IDbConnectionFactory db, IJournalEntryService journalEntryService)
    {
        _db = db;
        _journalEntryService = journalEntryService;
    }

    private const string SelectSql = @"
        SELECT c.ChequeId, c.ChequeNo, c.ChequeDate, c.Direction, c.Amount, c.DrawnOnBank, c.PartyId, p.PartyName,
               c.CostCenterId, cc.CostCenterName, c.JobId, j.JobName, c.BranchId, c.BankAccountId, c.Status,
               c.IssueOrReceiveDate, c.ClearedDate, c.BouncedDate, c.InitialJournalEntryId, c.ClearingJournalEntryId
        FROM Cheques c
        JOIN Parties p ON p.PartyId = c.PartyId
        LEFT JOIN CostCenters cc ON cc.CostCenterId = c.CostCenterId
        LEFT JOIN Jobs j ON j.JobId = c.JobId";

    public async Task<IReadOnlyList<ChequeResponse>> ListAsync(ChequeListQuery query, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var sql = SelectSql;
        var conditions = new List<string>();
        if (query.Direction is not null) conditions.Add("c.Direction = @Direction");
        if (query.Status is not null) conditions.Add("c.Status = @Status");
        if (query.PartyId is not null) conditions.Add("c.PartyId = @PartyId");
        if (query.BankAccountId is not null) conditions.Add("c.BankAccountId = @BankAccountId");
        if (query.BranchId is not null) conditions.Add("c.BranchId = @BranchId");
        if (query.CostCenterId is not null) conditions.Add("c.CostCenterId = @CostCenterId");
        if (query.JobId is not null) conditions.Add("c.JobId = @JobId");
        if (query.IssueOrReceiveDateFrom is not null) conditions.Add("c.IssueOrReceiveDate >= @IssueOrReceiveDateFrom");
        if (query.IssueOrReceiveDateTo is not null) conditions.Add("c.IssueOrReceiveDate <= @IssueOrReceiveDateTo");
        if (query.BouncedDateFrom is not null) conditions.Add("c.BouncedDate >= @BouncedDateFrom");
        if (query.BouncedDateTo is not null) conditions.Add("c.BouncedDate <= @BouncedDateTo");
        if (conditions.Count > 0) sql += " WHERE " + string.Join(" AND ", conditions);
        sql += " ORDER BY c.ChequeDate DESC";

        var rows = await conn.QueryAsync<ChequeResponse>(sql, query);
        return rows.ToList();
    }

    public async Task<ChequeResponse> GetAsync(int chequeId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<ChequeResponse>($"{SelectSql} WHERE c.ChequeId = @chequeId", new { chequeId });
        return row ?? throw NotFoundException.For("Cheque", chequeId);
    }

    public async Task<ChequeResponse> ReceiveAsync(ChequeReceiveRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var chequesInHandAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1100");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Receipt");

        var lines = new List<JournalEntryLineRequest>
        {
            new(chequesInHandAccountId, request.BranchId, request.CostCenterId, request.JobId, request.PartyId, request.Amount, 0,
                $"Cheque {request.ChequeNo} received"),
            new(request.CreditAccountId, request.BranchId, request.CostCenterId, request.JobId, request.PartyId, 0, request.Amount,
                $"Cheque {request.ChequeNo} received"),
        };

        var createRequest = new JournalEntryCreateRequest(request.BranchId, request.PeriodId, transactionTypeId,
            request.ChequeDate, request.ChequeNo, request.Narration ?? $"Cheque received from party {request.PartyId}", lines);

        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        var posted = await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);

        var chequeId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Cheques (ChequeNo, ChequeDate, Direction, Amount, DrawnOnBank, PartyId, CostCenterId, JobId, BranchId,
                                    BankAccountId, Status, IssueOrReceiveDate, InitialJournalEntryId)
              OUTPUT INSERTED.ChequeId
              VALUES (@ChequeNo, @ChequeDate, 'Received', @Amount, @DrawnOnBank, @PartyId, @CostCenterId, @JobId, @BranchId,
                      @BankAccountId, 'Pending', @ChequeDate, @JournalEntryId)",
            new { request.ChequeNo, request.ChequeDate, request.Amount, request.DrawnOnBank, request.PartyId,
                  request.CostCenterId, request.JobId, request.BranchId, request.BankAccountId, JournalEntryId = posted.JournalEntryId });

        return await GetAsync(chequeId, ct);
    }

    public async Task<ChequeResponse> IssueAsync(ChequeIssueRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var chequesPayableAccountId = await JobService.GetAccountIdByCodeAsync(conn, "2200");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Payment");

        var lines = new List<JournalEntryLineRequest>
        {
            new(request.DebitAccountId, request.BranchId, request.CostCenterId, request.JobId, request.PartyId, request.Amount, 0,
                $"Cheque {request.ChequeNo} issued"),
            new(chequesPayableAccountId, request.BranchId, request.CostCenterId, request.JobId, request.PartyId, 0, request.Amount,
                $"Cheque {request.ChequeNo} issued"),
        };

        var createRequest = new JournalEntryCreateRequest(request.BranchId, request.PeriodId, transactionTypeId,
            request.ChequeDate, request.ChequeNo, request.Narration ?? $"Cheque issued to party {request.PartyId}", lines);

        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        var posted = await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);

        var chequeId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Cheques (ChequeNo, ChequeDate, Direction, Amount, PartyId, CostCenterId, JobId, BranchId,
                                    BankAccountId, Status, IssueOrReceiveDate, InitialJournalEntryId)
              OUTPUT INSERTED.ChequeId
              VALUES (@ChequeNo, @ChequeDate, 'Issued', @Amount, @PartyId, @CostCenterId, @JobId, @BranchId,
                      @BankAccountId, 'Pending', @ChequeDate, @JournalEntryId)",
            new { request.ChequeNo, request.ChequeDate, request.Amount, request.PartyId,
                  request.CostCenterId, request.JobId, request.BranchId, request.BankAccountId, JournalEntryId = posted.JournalEntryId });

        return await GetAsync(chequeId, ct);
    }

    public async Task<ChequeResponse> ClearAsync(int chequeId, ChequeClearRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var cheque = await conn.QuerySingleOrDefaultAsync<Cheque>("SELECT * FROM Cheques WHERE ChequeId = @chequeId", new { chequeId });
        if (cheque is null) throw NotFoundException.For("Cheque", chequeId);
        if (cheque.Status != "Pending") throw new ConflictException($"Only pending cheques can be cleared (current status: {cheque.Status}).");

        var bankAccountId = cheque.BankAccountId;
        var memoAccountId = cheque.Direction == "Received"
            ? await JobService.GetAccountIdByCodeAsync(conn, "1100")   // Cheques in Hand
            : await JobService.GetAccountIdByCodeAsync(conn, "2200");  // Cheques Payable

        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Contra");

        var lines = cheque.Direction == "Received"
            ? new List<JournalEntryLineRequest>
              {
                  new(bankAccountId, cheque.BranchId, cheque.CostCenterId, cheque.JobId, cheque.PartyId, cheque.Amount, 0, $"Cheque {cheque.ChequeNo} cleared"),
                  new(memoAccountId, cheque.BranchId, cheque.CostCenterId, cheque.JobId, cheque.PartyId, 0, cheque.Amount, $"Cheque {cheque.ChequeNo} cleared"),
              }
            : new List<JournalEntryLineRequest>
              {
                  new(memoAccountId, cheque.BranchId, cheque.CostCenterId, cheque.JobId, cheque.PartyId, cheque.Amount, 0, $"Cheque {cheque.ChequeNo} cleared"),
                  new(bankAccountId, cheque.BranchId, cheque.CostCenterId, cheque.JobId, cheque.PartyId, 0, cheque.Amount, $"Cheque {cheque.ChequeNo} cleared"),
              };

        var createRequest = new JournalEntryCreateRequest(cheque.BranchId, request.PeriodId, transactionTypeId,
            request.ClearedDate, cheque.ChequeNo, $"Clearing of cheque {cheque.ChequeNo}", lines);

        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        var posted = await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);

        await conn.ExecuteAsync(
            @"UPDATE Cheques SET Status = 'Cleared', ClearedDate = @ClearedDate, ClearingJournalEntryId = @JournalEntryId
              WHERE ChequeId = @chequeId",
            new { request.ClearedDate, JournalEntryId = posted.JournalEntryId, chequeId });

        return await GetAsync(chequeId, ct);
    }

    public async Task<ChequeResponse> BounceAsync(int chequeId, ChequeBounceRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var cheque = await conn.QuerySingleOrDefaultAsync<Cheque>("SELECT * FROM Cheques WHERE ChequeId = @chequeId", new { chequeId });
        if (cheque is null) throw NotFoundException.For("Cheque", chequeId);
        if (cheque.Status != "Pending") throw new ConflictException($"Only pending cheques can be marked as bounced (current status: {cheque.Status}).");

        var memoAccountId = cheque.Direction == "Received"
            ? await JobService.GetAccountIdByCodeAsync(conn, "1100")
            : await JobService.GetAccountIdByCodeAsync(conn, "2200");

        // Find the "other side" account from the original entry so the reversal
        // reinstates exactly what it should (Advance from Customer, an Expense, etc.)
        var otherLine = await conn.QuerySingleAsync<JournalEntryLine>(
            "SELECT * FROM JournalEntryLines WHERE JournalEntryId = @InitialJournalEntryId AND AccountId <> @memoAccountId",
            new { cheque.InitialJournalEntryId, memoAccountId });

        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Contra");
        var narration = $"Bounced cheque {cheque.ChequeNo}" + (request.Reason is null ? "" : $" -- {request.Reason}");

        // Reverse the original: whichever side the memo account was on, flip it back.
        var lines = new List<JournalEntryLineRequest>
        {
            new(otherLine.AccountId, cheque.BranchId, otherLine.CostCenterId, otherLine.JobId, otherLine.PartyId,
                otherLine.CreditAmount, otherLine.DebitAmount, narration), // flipped back
            new(memoAccountId, cheque.BranchId, cheque.CostCenterId, cheque.JobId, cheque.PartyId,
                otherLine.DebitAmount, otherLine.CreditAmount, narration), // flipped back
        };

        var createRequest = new JournalEntryCreateRequest(cheque.BranchId, request.PeriodId, transactionTypeId,
            request.BouncedDate, cheque.ChequeNo, narration, lines);

        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);

        await conn.ExecuteAsync(
            "UPDATE Cheques SET Status = 'Bounced', BouncedDate = @BouncedDate WHERE ChequeId = @chequeId",
            new { request.BouncedDate, chequeId });

        return await GetAsync(chequeId, ct);
    }
}
