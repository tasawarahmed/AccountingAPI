using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;
using Microsoft.Data.SqlClient;

namespace AccountingApi.Services;

public record ReverseJournalEntryRequest(int PeriodId, string? Narration);

public record TransactionTypeResponse(int TransactionTypeId, string TypeName);

public interface IJournalEntryService
{
    Task<IReadOnlyList<TransactionTypeResponse>> ListTransactionTypesAsync(CancellationToken ct = default);
    Task<JournalEntryResponse> CreateDraftAsync(JournalEntryCreateRequest request, int createdByUserId, CancellationToken ct = default);
    Task<JournalEntryResponse> GetAsync(int journalEntryId, CancellationToken ct = default);
    Task<IReadOnlyList<JournalEntryListItem>> ListAsync(JournalEntryListQuery query, CancellationToken ct = default);
    Task<IReadOnlyList<JournalEntryLineListItem>> ListLinesAsync(JournalEntryLineListQuery query, CancellationToken ct = default);
    Task<JournalEntryResponse> UpdateDraftAsync(int journalEntryId, JournalEntryCreateRequest request, CancellationToken ct = default);
    Task VoidDraftAsync(int journalEntryId, CancellationToken ct = default);
    Task<JournalEntryResponse> PostAsync(int journalEntryId, int postedByUserId, CancellationToken ct = default);
    Task<JournalEntryResponse> ReverseAsync(int journalEntryId, ReverseJournalEntryRequest request, int reversedByUserId, CancellationToken ct = default);
}

public class JournalEntryService : IJournalEntryService
{
    private record JobCostCenterLookup(int JobId, int CostCenterId);
    private record CostCenterBranchLookup(int CostCenterId, int BranchId);

    private readonly IDbConnectionFactory _db;
    public JournalEntryService(IDbConnectionFactory db) => _db = db;

    public async Task<IReadOnlyList<TransactionTypeResponse>> ListTransactionTypesAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<TransactionTypeResponse>(
            "SELECT TransactionTypeId, TypeName FROM TransactionTypes ORDER BY TransactionTypeId");
        return rows.ToList();
    }

    // ---------------------------------------------------------------
    // Create (Draft)
    // ---------------------------------------------------------------

    public async Task<JournalEntryResponse> CreateDraftAsync(JournalEntryCreateRequest request, int createdByUserId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        request = request with { Lines = await ResolveLineCostCentersAsync(conn, request.Lines, ct) };
        await ValidateStructureAsync(conn, request, ct);
        await EnsurePeriodOpenAsync(conn, request.PeriodId, ct);

        using var transaction = conn.BeginTransaction();
        try
        {
            var journalEntryId = await conn.QuerySingleAsync<int>(
                @"INSERT INTO JournalEntries (EntryNo, BranchId, PeriodId, TransactionTypeId, EntryDate, ReferenceNo, Narration, Status, CreatedBy)
                  OUTPUT INSERTED.JournalEntryId
                  VALUES (@TempEntryNo, @BranchId, @PeriodId, @TransactionTypeId, @EntryDate, @ReferenceNo, @Narration, 'Draft', @CreatedBy)",
                new
                {
                    TempEntryNo = Guid.NewGuid().ToString("N")[..20],
                    request.BranchId, request.PeriodId, request.TransactionTypeId, request.EntryDate,
                    request.ReferenceNo, request.Narration, CreatedBy = createdByUserId,
                }, transaction);

            var entryNo = $"JV-{request.EntryDate.Year}-{journalEntryId:D6}";
            await conn.ExecuteAsync("UPDATE JournalEntries SET EntryNo = @entryNo WHERE JournalEntryId = @journalEntryId",
                new { entryNo, journalEntryId }, transaction);

            short lineNo = 1;
            foreach (var line in request.Lines)
            {
                await conn.ExecuteAsync(
                    @"INSERT INTO JournalEntryLines (JournalEntryId, LineNos, AccountId, BranchId, CostCenterId, JobId, PartyId, DebitAmount, CreditAmount, Description)
                      VALUES (@journalEntryId, @lineNo, @AccountId, @BranchId, @CostCenterId, @JobId, @PartyId, @DebitAmount, @CreditAmount, @Description)",
                    new
                    {
                        journalEntryId, lineNo, line.AccountId, line.BranchId, line.CostCenterId, line.JobId, line.PartyId,
                        line.DebitAmount, line.CreditAmount, line.Description,
                    }, transaction);
                lineNo++;
            }

            transaction.Commit();
            return await GetAsync(journalEntryId, ct);
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    public async Task<JournalEntryResponse> UpdateDraftAsync(int journalEntryId, JournalEntryCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var status = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT Status FROM JournalEntries WHERE JournalEntryId = @journalEntryId", new { journalEntryId });
        if (status is null) throw NotFoundException.For("JournalEntry", journalEntryId);
        if (status != "Draft") throw new ConflictException($"Only draft entries can be edited (current status: {status}).");

        request = request with { Lines = await ResolveLineCostCentersAsync(conn, request.Lines, ct) };
        await ValidateStructureAsync(conn, request, ct);
        await EnsurePeriodOpenAsync(conn, request.PeriodId, ct);

        using var transaction = conn.BeginTransaction();
        try
        {
            await conn.ExecuteAsync(
                @"UPDATE JournalEntries SET BranchId = @BranchId, PeriodId = @PeriodId, TransactionTypeId = @TransactionTypeId,
                         EntryDate = @EntryDate, ReferenceNo = @ReferenceNo, Narration = @Narration
                  WHERE JournalEntryId = @journalEntryId",
                new { journalEntryId, request.BranchId, request.PeriodId, request.TransactionTypeId,
                      request.EntryDate, request.ReferenceNo, request.Narration }, transaction);

            await conn.ExecuteAsync("DELETE FROM JournalEntryLines WHERE JournalEntryId = @journalEntryId", new { journalEntryId }, transaction);

            short lineNo = 1;
            foreach (var line in request.Lines)
            {
                await conn.ExecuteAsync(
                    @"INSERT INTO JournalEntryLines (JournalEntryId, LineNos, AccountId, BranchId, CostCenterId, JobId, PartyId, DebitAmount, CreditAmount, Description)
                      VALUES (@journalEntryId, @lineNo, @AccountId, @BranchId, @CostCenterId, @JobId, @PartyId, @DebitAmount, @CreditAmount, @Description)",
                    new { journalEntryId, lineNo, line.AccountId, line.BranchId, line.CostCenterId, line.JobId, line.PartyId,
                          line.DebitAmount, line.CreditAmount, line.Description }, transaction);
                lineNo++;
            }

            transaction.Commit();
            return await GetAsync(journalEntryId, ct);
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    public async Task VoidDraftAsync(int journalEntryId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var status = await conn.QuerySingleOrDefaultAsync<string>(
            "SELECT Status FROM JournalEntries WHERE JournalEntryId = @journalEntryId", new { journalEntryId });
        if (status is null) throw NotFoundException.For("JournalEntry", journalEntryId);
        if (status != "Draft") throw new ConflictException($"Only draft entries can be voided (current status: {status}).");

        await conn.ExecuteAsync("UPDATE JournalEntries SET Status = 'Void' WHERE JournalEntryId = @journalEntryId", new { journalEntryId });
    }

    // ---------------------------------------------------------------
    // Read
    // ---------------------------------------------------------------

    public async Task<JournalEntryResponse> GetAsync(int journalEntryId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var header = await conn.QuerySingleOrDefaultAsync<JournalEntry>(
            "SELECT * FROM JournalEntries WHERE JournalEntryId = @journalEntryId", new { journalEntryId });
        if (header is null) throw NotFoundException.For("JournalEntry", journalEntryId);

        var lines = (await conn.QueryAsync<JournalEntryLineResponse>(
            @"SELECT jel.JournalEntryLineId, jel.LineNos, jel.AccountId, a.AccountCode, a.AccountName,
                     jel.BranchId, jel.CostCenterId, cc.CostCenterName, jel.JobId, j.JobName, jel.PartyId, p.PartyName,
                     jel.DebitAmount, jel.CreditAmount, jel.Description
              FROM JournalEntryLines jel
              JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
              LEFT JOIN CostCenters cc ON cc.CostCenterId = jel.CostCenterId
              LEFT JOIN Jobs j ON j.JobId = jel.JobId
              LEFT JOIN Parties p ON p.PartyId = jel.PartyId
              WHERE jel.JournalEntryId = @journalEntryId
              ORDER BY jel.LineNos",
            new { journalEntryId })).ToList();

        return new JournalEntryResponse(header.JournalEntryId, header.EntryNo, header.BranchId, header.PeriodId,
            header.TransactionTypeId, header.EntryDate, header.ReferenceNo, header.Narration, header.Status,
            header.CreatedBy, header.CreatedAt, header.PostedBy, header.PostedAt, header.ReversedEntryId, lines);
    }

    public async Task<IReadOnlyList<JournalEntryListItem>> ListAsync(JournalEntryListQuery query, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var sql = @"
            SELECT je.JournalEntryId, je.EntryNo, je.BranchId, je.EntryDate, je.Status, tt.TypeName AS TransactionTypeName,
                   (SELECT ISNULL(SUM(DebitAmount), 0) FROM JournalEntryLines WHERE JournalEntryId = je.JournalEntryId) AS TotalAmount,
                   je.Narration
            FROM JournalEntries je
            JOIN TransactionTypes tt ON tt.TransactionTypeId = je.TransactionTypeId
            WHERE 1 = 1";

        if (query.BranchId is not null) sql += " AND je.BranchId = @BranchId";
        if (query.PeriodId is not null) sql += " AND je.PeriodId = @PeriodId";
        if (query.Status is not null) sql += " AND je.Status = @Status";
        if (query.FromDate is not null) sql += " AND je.EntryDate >= @FromDate";
        if (query.ToDate is not null) sql += " AND je.EntryDate <= @ToDate";
        if (query.CostCenterId is not null)
            sql += " AND EXISTS (SELECT 1 FROM JournalEntryLines jel WHERE jel.JournalEntryId = je.JournalEntryId AND jel.CostCenterId = @CostCenterId)";
        if (query.JobId is not null)
            sql += " AND EXISTS (SELECT 1 FROM JournalEntryLines jel WHERE jel.JournalEntryId = je.JournalEntryId AND jel.JobId = @JobId)";
        if (query.EntryNo is not null) sql += " AND je.EntryNo = @EntryNo";
        if (query.TransactionTypeId is not null) sql += " AND je.TransactionTypeId = @TransactionTypeId";
        if (query.CreatedBy is not null) sql += " AND je.CreatedBy = @CreatedBy";
        if (query.PostedBy is not null) sql += " AND je.PostedBy = @PostedBy";
        if (query.CreatedAtFrom is not null) sql += " AND je.CreatedAt >= @CreatedAtFrom";
        if (query.CreatedAtTo is not null) sql += " AND je.CreatedAt <= @CreatedAtTo";
        if (query.PostedAtFrom is not null) sql += " AND je.PostedAt >= @PostedAtFrom";
        if (query.PostedAtTo is not null) sql += " AND je.PostedAt <= @PostedAtTo";
        sql += " ORDER BY je.EntryDate DESC, je.JournalEntryId DESC";

        var rows = await conn.QueryAsync<JournalEntryListItem>(sql, query);
        return rows.ToList();
    }

    public async Task<IReadOnlyList<JournalEntryLineListItem>> ListLinesAsync(JournalEntryLineListQuery query, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var sql = @"
            SELECT jel.JournalEntryLineId, jel.JournalEntryId, je.EntryNo, je.EntryDate, je.Status,
                   jel.LineNos, jel.AccountId, a.AccountCode, a.AccountName,
                   jel.BranchId, jel.CostCenterId, cc.CostCenterName, jel.JobId, j.JobName,
                   jel.PartyId, p.PartyName, jel.DebitAmount, jel.CreditAmount, jel.Description
            FROM JournalEntryLines jel
            JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
            JOIN ChartOfAccounts a ON a.AccountId = jel.AccountId
            LEFT JOIN CostCenters cc ON cc.CostCenterId = jel.CostCenterId
            LEFT JOIN Jobs j ON j.JobId = jel.JobId
            LEFT JOIN Parties p ON p.PartyId = jel.PartyId
            WHERE 1 = 1";

        if (query.JournalEntryId is not null) sql += " AND jel.JournalEntryId = @JournalEntryId";
        if (query.AccountId is not null) sql += " AND jel.AccountId = @AccountId";
        // Effective branch: the line's own override if set, otherwise the
        // parent entry's branch -- matches how branch filtering behaves
        // everywhere else in this API (reports, the entries list, etc.).
        if (query.BranchId is not null) sql += " AND COALESCE(jel.BranchId, je.BranchId) = @BranchId";
        if (query.CostCenterId is not null) sql += " AND jel.CostCenterId = @CostCenterId";
        if (query.JobId is not null) sql += " AND jel.JobId = @JobId";
        if (query.PartyId is not null) sql += " AND jel.PartyId = @PartyId";
        sql += " ORDER BY je.EntryDate DESC, je.JournalEntryId DESC, jel.LineNos ASC";

        var rows = await conn.QueryAsync<JournalEntryLineListItem>(sql, query);
        return rows.ToList();
    }

    // ---------------------------------------------------------------
    // Post
    // ---------------------------------------------------------------

    public async Task<JournalEntryResponse> PostAsync(int journalEntryId, int postedByUserId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var entry = await conn.QuerySingleOrDefaultAsync<JournalEntry>(
            "SELECT * FROM JournalEntries WHERE JournalEntryId = @journalEntryId", new { journalEntryId });
        if (entry is null) throw NotFoundException.For("JournalEntry", journalEntryId);
        if (entry.Status != "Draft") throw new ConflictException($"Only draft entries can be posted (current status: {entry.Status}).");

        await EnsurePeriodOpenAsync(conn, entry.PeriodId, ct);

        var lines = (await conn.QueryAsync<JournalEntryLine>(
            "SELECT * FROM JournalEntryLines WHERE JournalEntryId = @journalEntryId", new { journalEntryId })).ToList();
        if (lines.Count < 2)
            throw new ValidationException("A journal entry needs at least two lines before it can be posted.");

        var totalDebit = lines.Sum(l => l.DebitAmount);
        var totalCredit = lines.Sum(l => l.CreditAmount);
        if (totalDebit != totalCredit)
            throw new ValidationException($"Entry does not balance: total debit {totalDebit:N2} vs total credit {totalCredit:N2}.");

        var accountIds = lines.Select(l => l.AccountId).Distinct().ToList();
        var nonPostable = await conn.QueryAsync<string>(
            "SELECT AccountCode FROM ChartOfAccounts WHERE AccountId IN @accountIds AND (AllowDirectPosting = 0 OR IsActive = 0)",
            new { accountIds });
        var nonPostableList = nonPostable.ToList();
        if (nonPostableList.Count > 0)
            throw new ValidationException($"Cannot post to control or inactive account(s): {string.Join(", ", nonPostableList)}.");

        try
        {
            // The UPDATE below also re-checks debit=credit via trg_JournalEntries_ValidatePosting --
            // an intentional belt-and-suspenders backstop at the database layer.
            await conn.ExecuteAsync(
                @"UPDATE JournalEntries SET Status = 'Posted', PostedBy = @postedByUserId, PostedAt = SYSUTCDATETIME()
                  WHERE JournalEntryId = @journalEntryId",
                new { journalEntryId, postedByUserId });
        }
        catch (SqlException ex) when (ex.Number == 51000)
        {
            throw new ValidationException("Entry failed the database's balance check at posting time.");
        }

        return await GetAsync(journalEntryId, ct);
    }

    // ---------------------------------------------------------------
    // Reverse
    // ---------------------------------------------------------------

    public async Task<JournalEntryResponse> ReverseAsync(int journalEntryId, ReverseJournalEntryRequest request, int reversedByUserId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var entry = await conn.QuerySingleOrDefaultAsync<JournalEntry>(
            "SELECT * FROM JournalEntries WHERE JournalEntryId = @journalEntryId", new { journalEntryId });
        if (entry is null) throw NotFoundException.For("JournalEntry", journalEntryId);
        if (entry.Status != "Posted") throw new ConflictException($"Only posted entries can be reversed (current status: {entry.Status}).");

        await EnsurePeriodOpenAsync(conn, request.PeriodId, ct);

        var originalLines = (await conn.QueryAsync<JournalEntryLine>(
            "SELECT * FROM JournalEntryLines WHERE JournalEntryId = @journalEntryId ORDER BY LineNos", new { journalEntryId })).ToList();

        var accountIds = originalLines.Select(l => l.AccountId).Distinct().ToList();
        var nonPostable = (await conn.QueryAsync<string>(
            "SELECT AccountCode FROM ChartOfAccounts WHERE AccountId IN @accountIds AND (AllowDirectPosting = 0 OR IsActive = 0)",
            new { accountIds })).ToList();
        if (nonPostable.Count > 0)
            throw new ValidationException(
                $"Cannot reverse: account(s) {string.Join(", ", nonPostable)} are no longer postable (deactivated since the original entry was posted).");

        var entryDate = DateOnly.FromDateTime(DateTime.UtcNow);
        var narration = request.Narration ?? $"Reversal of {entry.EntryNo}";

        // Everything below -- the new reversing entry, its lines, marking it Posted,
        // linking it back to the original, and marking the original Reversed -- happens
        // in one transaction. If anything fails, none of it applies; there is no
        // intermediate state where an unposted or unlinked reversal can be left behind.
        using var transaction = conn.BeginTransaction();
        try
        {
            var newEntryId = await conn.QuerySingleAsync<int>(
                @"INSERT INTO JournalEntries (EntryNo, BranchId, PeriodId, TransactionTypeId, EntryDate, ReferenceNo, Narration, Status, CreatedBy, ReversedEntryId)
                  OUTPUT INSERTED.JournalEntryId
                  VALUES (@TempEntryNo, @BranchId, @PeriodId, @TransactionTypeId, @EntryDate, @ReferenceNo, @Narration, 'Draft', @CreatedBy, @ReversedEntryId)",
                new
                {
                    TempEntryNo = Guid.NewGuid().ToString("N")[..20],
                    entry.BranchId, request.PeriodId, entry.TransactionTypeId, EntryDate = entryDate,
                    entry.ReferenceNo, Narration = narration, CreatedBy = reversedByUserId, ReversedEntryId = journalEntryId,
                }, transaction);

            var newEntryNo = $"JV-{entryDate.Year}-{newEntryId:D6}";
            await conn.ExecuteAsync("UPDATE JournalEntries SET EntryNo = @newEntryNo WHERE JournalEntryId = @newEntryId",
                new { newEntryNo, newEntryId }, transaction);

            short lineNo = 1;
            foreach (var line in originalLines)
            {
                await conn.ExecuteAsync(
                    @"INSERT INTO JournalEntryLines (JournalEntryId, LineNos, AccountId, BranchId, CostCenterId, JobId, PartyId, DebitAmount, CreditAmount, Description)
                      VALUES (@newEntryId, @lineNo, @AccountId, @BranchId, @CostCenterId, @JobId, @PartyId, @DebitAmount, @CreditAmount, @Description)",
                    new
                    {
                        newEntryId, lineNo, line.AccountId, line.BranchId, line.CostCenterId, line.JobId, line.PartyId,
                        DebitAmount = line.CreditAmount,  // flipped
                        CreditAmount = line.DebitAmount,  // flipped
                        Description = $"Reversal of {entry.EntryNo}" + (line.Description is null ? "" : $" -- {line.Description}"),
                    }, transaction);
                lineNo++;
            }

            // Mirrors trg_JournalEntries_ValidatePosting's own check; the trigger still
            // runs too and would roll back this entire transaction if it disagreed.
            await conn.ExecuteAsync(
                @"UPDATE JournalEntries SET Status = 'Posted', PostedBy = @reversedByUserId, PostedAt = SYSUTCDATETIME()
                  WHERE JournalEntryId = @newEntryId",
                new { newEntryId, reversedByUserId }, transaction);

            await conn.ExecuteAsync("UPDATE JournalEntries SET Status = 'Reversed' WHERE JournalEntryId = @journalEntryId",
                new { journalEntryId }, transaction);

            transaction.Commit();
            return await GetAsync(newEntryId, ct);
        }
        catch (SqlException ex) when (ex.Number == 51000)
        {
            transaction.Rollback();
            throw new ValidationException("Reversal failed the database's balance check at posting time.");
        }
        catch
        {
            transaction.Rollback();
            throw;
        }
    }

    // ---------------------------------------------------------------
    // Shared validation
    // ---------------------------------------------------------------

    private static async Task EnsurePeriodOpenAsync(System.Data.IDbConnection conn, int periodId, CancellationToken ct)
    {
        var isClosed = await conn.QuerySingleOrDefaultAsync<bool?>(
            "SELECT IsClosed FROM AccountingPeriods WHERE PeriodId = @periodId", new { periodId });
        if (isClosed is null) throw NotFoundException.For("Period", periodId);
        if (isClosed.Value) throw new ConflictException("This accounting period is closed; no new postings are allowed into it.");
    }

    /// <summary>
    /// If a line is tagged to a job but doesn't state its own cost center,
    /// fills it in from that job's own cost center (Jobs.CostCenterId is
    /// NOT NULL, so this is always resolvable). If a line states BOTH a job
    /// and an explicit cost center, they must agree -- mirrors what
    /// trg_JournalEntryLines_ValidateCostCenterBranch enforces in the
    /// database, just with a clearer message before any INSERT is attempted.
    /// </summary>
    private static async Task<IReadOnlyList<JournalEntryLineRequest>> ResolveLineCostCentersAsync(
        System.Data.IDbConnection conn, IReadOnlyList<JournalEntryLineRequest> lines, CancellationToken ct)
    {
        var jobIds = lines.Where(l => l.JobId is not null).Select(l => l.JobId!.Value).Distinct().ToList();
        if (jobIds.Count == 0) return lines;

        var jobCostCenters = (await conn.QueryAsync<JobCostCenterLookup>(
            "SELECT JobId, CostCenterId FROM Jobs WHERE JobId IN @jobIds", new { jobIds }))
            .ToDictionary(p => p.JobId, p => p.CostCenterId);

        var resolved = new List<JournalEntryLineRequest>(lines.Count);
        foreach (var line in lines)
        {
            if (line.JobId is not null && jobCostCenters.TryGetValue(line.JobId.Value, out var derivedCostCenterId))
            {
                if (line.CostCenterId is not null && line.CostCenterId != derivedCostCenterId)
                    throw new ValidationException(
                        $"A line references job {line.JobId} but its CostCenterId ({line.CostCenterId}) doesn't match that job's own cost center ({derivedCostCenterId}).");
                resolved.Add(line with { CostCenterId = derivedCostCenterId });
            }
            else
            {
                resolved.Add(line);
            }
        }
        return resolved;
    }

    private static async Task ValidateStructureAsync(System.Data.IDbConnection conn, JournalEntryCreateRequest request, CancellationToken ct)
    {
        if (request.Lines is null || request.Lines.Count < 2)
            throw new ValidationException("A journal entry needs at least two lines.");

        foreach (var (line, index) in request.Lines.Select((l, i) => (l, i)))
        {
            var debitSet = line.DebitAmount > 0;
            var creditSet = line.CreditAmount > 0;
            if (debitSet == creditSet) // both true or both false
                throw new ValidationException($"Line {index + 1}: exactly one of DebitAmount/CreditAmount must be greater than zero.");
            if (line.DebitAmount < 0 || line.CreditAmount < 0)
                throw new ValidationException($"Line {index + 1}: amounts cannot be negative.");
        }

        var branchExists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM Branches WHERE BranchId = @BranchId AND IsActive = 1", request);
        if (branchExists == 0) throw new ValidationException($"Branch {request.BranchId} does not exist or is inactive.");

        var typeExists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM TransactionTypes WHERE TransactionTypeId = @TransactionTypeId", request);
        if (typeExists == 0) throw new ValidationException($"TransactionType {request.TransactionTypeId} does not exist.");

        var accountIds = request.Lines.Select(l => l.AccountId).Distinct().ToList();
        var validAccountCount = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(DISTINCT AccountId) FROM ChartOfAccounts WHERE AccountId IN @accountIds AND IsActive = 1", new { accountIds });
        if (validAccountCount != accountIds.Count)
            throw new ValidationException("One or more lines reference an account that does not exist or is inactive.");

        var branchOverrideIds = request.Lines.Where(l => l.BranchId is not null).Select(l => l.BranchId!.Value).Distinct().ToList();
        if (branchOverrideIds.Count > 0)
        {
            var validBranchCount = await conn.QuerySingleAsync<int>(
                "SELECT COUNT(DISTINCT BranchId) FROM Branches WHERE BranchId IN @branchOverrideIds AND IsActive = 1", new { branchOverrideIds });
            if (validBranchCount != branchOverrideIds.Count)
                throw new ValidationException("One or more lines specify a branch override that does not exist or is inactive.");
        }

        var jobIds = request.Lines.Where(l => l.JobId is not null).Select(l => l.JobId!.Value).Distinct().ToList();
        if (jobIds.Count > 0)
        {
            var validJobCount = await conn.QuerySingleAsync<int>("SELECT COUNT(DISTINCT JobId) FROM Jobs WHERE JobId IN @jobIds", new { jobIds });
            if (validJobCount != jobIds.Count)
                throw new ValidationException("One or more lines reference a job that does not exist.");
        }

        var partyIds = request.Lines.Where(l => l.PartyId is not null).Select(l => l.PartyId!.Value).Distinct().ToList();
        if (partyIds.Count > 0)
        {
            var validPartyCount = await conn.QuerySingleAsync<int>("SELECT COUNT(DISTINCT PartyId) FROM Parties WHERE PartyId IN @partyIds", new { partyIds });
            if (validPartyCount != partyIds.Count)
                throw new ValidationException("One or more lines reference a party that does not exist.");
        }

        var costCenterIds = request.Lines.Where(l => l.CostCenterId is not null).Select(l => l.CostCenterId!.Value).Distinct().ToList();
        if (costCenterIds.Count > 0)
        {
            var costCenterBranches = (await conn.QueryAsync<CostCenterBranchLookup>(
                "SELECT CostCenterId, BranchId FROM CostCenters WHERE CostCenterId IN @costCenterIds AND IsActive = 1", new { costCenterIds }))
                .ToDictionary(c => c.CostCenterId, c => c.BranchId);

            if (costCenterBranches.Count != costCenterIds.Count)
                throw new ValidationException("One or more lines reference a cost center that does not exist or is inactive.");

            foreach (var (line, index) in request.Lines.Select((l, i) => (l, i)))
            {
                if (line.CostCenterId is null) continue;
                var effectiveBranchId = line.BranchId ?? request.BranchId;
                if (costCenterBranches[line.CostCenterId.Value] != effectiveBranchId)
                    throw new ValidationException(
                        $"Line {index + 1}: cost center {line.CostCenterId} does not belong to its effective branch ({effectiveBranchId}).");
            }
        }
    }
}
