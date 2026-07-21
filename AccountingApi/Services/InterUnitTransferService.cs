using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;

namespace AccountingApi.Services;

public interface IInterUnitTransferService
{
    Task<JournalEntryResponse> TransferAsync(InterUnitTransferRequest request, int userId, CancellationToken ct = default);
}

/// <summary>
/// Moves cash between any two organizational units -- Head Office and a
/// Branch, a Cost Center, or a Job directly, or peer-to-peer -- by posting a
/// single 4-line entry that uses the Inter-Unit Current Account (1400) on
/// both sides. Each side's own two lines balance independently, so the
/// sending and receiving units' own ledgers stay correct even though value
/// crossed a boundary. See BasicSchema.sql Section 1 / the account's seed
/// comment for why one account, not separate Due-To/Due-From accounts.
///
/// This endpoint assumes a cash movement (Bank, account 1010) on both sides.
/// For a non-cash inter-unit allocation (e.g. a cost recharge with no funds
/// actually moving), construct the entry directly via the journal entries
/// endpoint using the Inter-Unit Current Account as one side of each line.
/// </summary>
public class InterUnitTransferService : IInterUnitTransferService
{
    private record UnitResolution(int BranchId, int? CostCenterId, int? JobId, string Description);

    private readonly IDbConnectionFactory _db;
    private readonly IJournalEntryService _journalEntryService;

    public InterUnitTransferService(IDbConnectionFactory db, IJournalEntryService journalEntryService)
    {
        _db = db;
        _journalEntryService = journalEntryService;
    }

    public async Task<JournalEntryResponse> TransferAsync(InterUnitTransferRequest request, int userId, CancellationToken ct = default)
    {
        if (request.Amount <= 0) throw new ValidationException("Amount must be greater than zero.");

        using var conn = await _db.OpenConnectionAsync(ct);

        var from = await ResolveUnitAsync(conn, request.FromBranchId, request.FromCostCenterId, request.FromJobId, "From");
        var to = await ResolveUnitAsync(conn, request.ToBranchId, request.ToCostCenterId, request.ToJobId, "To");

        if (from.BranchId == to.BranchId && from.CostCenterId == to.CostCenterId && from.JobId == to.JobId)
            throw new ValidationException("From and To resolve to the same unit -- nothing to transfer.");

        var bankAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1010");
        var interUnitAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1400");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Inter-Unit Transfer");

        var narration = request.Narration ?? $"Inter-unit transfer: {from.Description} -> {to.Description}";

        var lines = new List<JournalEntryLineRequest>
        {
            // Receiving side gains cash, and records the corresponding inter-unit liability.
            new(bankAccountId, to.BranchId, to.CostCenterId, to.JobId, null, request.Amount, 0, $"Received from {from.Description}"),
            new(interUnitAccountId, to.BranchId, to.CostCenterId, to.JobId, null, 0, request.Amount, $"Inter-unit: received from {from.Description}"),
            // Sending side gives up cash, and records the corresponding inter-unit receivable.
            new(interUnitAccountId, from.BranchId, from.CostCenterId, from.JobId, null, request.Amount, 0, $"Inter-unit: sent to {to.Description}"),
            new(bankAccountId, from.BranchId, from.CostCenterId, from.JobId, null, 0, request.Amount, $"Sent to {to.Description}"),
        };

        var createRequest = new JournalEntryCreateRequest(
            from.BranchId, request.PeriodId, transactionTypeId, request.TransferDate, null, narration, lines);

        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        return await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);
    }

    private static async Task<UnitResolution> ResolveUnitAsync(
        System.Data.IDbConnection conn, int? branchId, int? costCenterId, int? jobId, string sideLabel)
    {
        var specifiedCount = new[] { branchId is not null, costCenterId is not null, jobId is not null }.Count(b => b);
        if (specifiedCount != 1)
            throw new ValidationException($"{sideLabel}: specify exactly one of BranchId, CostCenterId, or JobId.");

        if (jobId is not null)
        {
            var job = await conn.QuerySingleOrDefaultAsync<Job>("SELECT * FROM Jobs WHERE JobId = @jobId", new { jobId });
            if (job is null) throw NotFoundException.For("Job", jobId.Value);
            if (job.Status != "Open") throw new ConflictException($"{sideLabel}: job '{job.JobCode}' is {job.Status.ToLowerInvariant()}.");
            return new UnitResolution(job.BranchId, job.CostCenterId, job.JobId, $"job {job.JobCode}");
        }

        if (costCenterId is not null)
        {
            var cc = await conn.QuerySingleOrDefaultAsync<CostCenter>(
                "SELECT * FROM CostCenters WHERE CostCenterId = @costCenterId AND IsActive = 1", new { costCenterId });
            if (cc is null) throw new ValidationException($"{sideLabel}: cost center {costCenterId} does not exist or is inactive.");
            return new UnitResolution(cc.BranchId, cc.CostCenterId, null, $"cost center {cc.CostCenterName}");
        }

        var branch = await conn.QuerySingleOrDefaultAsync<Branch>(
            "SELECT * FROM Branches WHERE BranchId = @branchId AND IsActive = 1", new { branchId });
        if (branch is null) throw new ValidationException($"{sideLabel}: branch {branchId} does not exist or is inactive.");
        return new UnitResolution(branch.BranchId, null, null, $"branch {branch.BranchName}");
    }
}
