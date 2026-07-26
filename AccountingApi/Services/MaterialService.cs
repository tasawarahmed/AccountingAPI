using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;

namespace AccountingApi.Services;

public interface IMaterialService
{
    Task<IReadOnlyList<UnitOfMeasureResponse>> ListUnitsOfMeasureAsync(CancellationToken ct = default);
    Task<IReadOnlyList<ItemResponse>> ListItemsAsync(CancellationToken ct = default);
    Task<ItemResponse> CreateItemAsync(ItemCreateRequest request, CancellationToken ct = default);

    Task<MaterialTransactionResponse> PurchaseAsync(MaterialPurchaseRequest request, int userId, CancellationToken ct = default);
    Task<MaterialTransactionResponse> DirectPurchaseForJobAsync(MaterialDirectPurchaseForJobRequest request, int userId, CancellationToken ct = default);
    Task<(MaterialTransactionResponse Out, MaterialTransactionResponse In)> IssueToJobAsync(MaterialIssueToJobRequest request, int userId, CancellationToken ct = default);
    Task<(MaterialTransactionResponse Out, MaterialTransactionResponse In)> ReturnFromJobAsync(MaterialReturnFromJobRequest request, int userId, CancellationToken ct = default);
    Task<(MaterialTransactionResponse Out, MaterialTransactionResponse In)> TransferBetweenJobsAsync(MaterialTransferBetweenJobsRequest request, int userId, CancellationToken ct = default);

    Task<IReadOnlyList<ItemStockBalance>> GetStockBalanceAsync(int itemId, CancellationToken ct = default);
}

public class MaterialService : IMaterialService
{
    private readonly IDbConnectionFactory _db;
    private readonly IJournalEntryService _journalEntryService;

    public MaterialService(IDbConnectionFactory db, IJournalEntryService journalEntryService)
    {
        _db = db;
        _journalEntryService = journalEntryService;
    }

    // ---------------------------------------------------------------
    // Masters
    // ---------------------------------------------------------------

    public async Task<IReadOnlyList<UnitOfMeasureResponse>> ListUnitsOfMeasureAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<UnitOfMeasureResponse>("SELECT UOMId, UOMCode, UOMName FROM UnitsOfMeasure ORDER BY UOMCode");
        return rows.ToList();
    }

    public async Task<IReadOnlyList<ItemResponse>> ListItemsAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<ItemResponse>(
            @"SELECT i.ItemId, i.ItemCode, i.ItemName, i.DeliveryUOMId, du.UOMCode AS DeliveryUOMCode,
                     i.ConsumptionUOMId, cu.UOMCode AS ConsumptionUOMCode, i.ConversionFactor, i.IsActive
              FROM Items i
              JOIN UnitsOfMeasure du ON du.UOMId = i.DeliveryUOMId
              JOIN UnitsOfMeasure cu ON cu.UOMId = i.ConsumptionUOMId
              ORDER BY i.ItemName");
        return rows.ToList();
    }

    public async Task<ItemResponse> CreateItemAsync(ItemCreateRequest request, CancellationToken ct = default)
    {
        if (request.ConversionFactor <= 0) throw new ValidationException("ConversionFactor must be greater than zero.");

        using var conn = await _db.OpenConnectionAsync(ct);
        var codeExists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM Items WHERE ItemCode = @ItemCode", new { request.ItemCode });
        if (codeExists > 0) throw new ConflictException($"Item code '{request.ItemCode}' is already in use.");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Items (ItemCode, ItemName, DeliveryUOMId, ConsumptionUOMId, ConversionFactor)
              OUTPUT INSERTED.ItemId
              VALUES (@ItemCode, @ItemName, @DeliveryUOMId, @ConsumptionUOMId, @ConversionFactor)",
            request);

        return (await ListItemsAsync(ct)).First(i => i.ItemId == newId);
    }

    // ---------------------------------------------------------------
    // Purchase into a branch's central inventory (no cost center --
    // central inventory is a branch-level concept in this model)
    // ---------------------------------------------------------------

    public async Task<MaterialTransactionResponse> PurchaseAsync(MaterialPurchaseRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var item = await GetItemOrThrowAsync(conn, request.ItemId);
        var consumptionQty = request.DeliveryQty * item.ConversionFactor;

        var inventoryAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1300");
        var payableAccountId = await JobService.GetAccountIdByCodeAsync(conn, "2000");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Purchase Invoice");

        var lines = new List<JournalEntryLineRequest>
        {
            new(inventoryAccountId, request.BranchId, null, null, null, request.TotalCost, 0, $"Purchase of {item.ItemName}"),
            new(payableAccountId, request.BranchId, null, null, request.VendorPartyId, 0, request.TotalCost, $"Payable for {item.ItemName}"),
        };

        var entry = await CreateAndPostAsync(request.BranchId, request.PeriodId, transactionTypeId, request.TransactionDate,
            request.Narration ?? $"Purchase: {item.ItemName}", lines, userId, ct);

        var inventoryLine = entry.Lines.First(l => l.AccountId == inventoryAccountId);

        return await RecordMaterialTransactionAsync(conn, inventoryLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, request.BranchId, costCenterId: null, jobId: null, "Purchase", qtyIn: consumptionQty, qtyOut: 0,
            unitCost: request.TotalCost / consumptionQty, entry.JournalEntryId, item.ItemName, ct);
    }

    // ---------------------------------------------------------------
    // Direct purchase straight to a job (never touches central inventory)
    // ---------------------------------------------------------------

    public async Task<MaterialTransactionResponse> DirectPurchaseForJobAsync(MaterialDirectPurchaseForJobRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var item = await GetItemOrThrowAsync(conn, request.ItemId);
        var job = await GetJobOrThrowAsync(conn, request.JobId);
        var consumptionQty = request.DeliveryQty * item.ConversionFactor;

        var wipAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1500");
        var payableAccountId = await JobService.GetAccountIdByCodeAsync(conn, "2000");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Purchase Invoice");

        var lines = new List<JournalEntryLineRequest>
        {
            new(wipAccountId, job.BranchId, job.CostCenterId, request.JobId, null, request.TotalCost, 0, $"Direct purchase of {item.ItemName} for {job.JobCode}"),
            new(payableAccountId, job.BranchId, null, null, request.VendorPartyId, 0, request.TotalCost, $"Payable for {item.ItemName}"),
        };

        var entry = await CreateAndPostAsync(job.BranchId, request.PeriodId, transactionTypeId, request.TransactionDate,
            request.Narration ?? $"Direct purchase for job {job.JobCode}: {item.ItemName}", lines, userId, ct);

        var wipLine = entry.Lines.First(l => l.AccountId == wipAccountId);

        return await RecordMaterialTransactionAsync(conn, wipLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, job.BranchId, job.CostCenterId, request.JobId, "DirectPurchase", qtyIn: consumptionQty, qtyOut: 0,
            unitCost: request.TotalCost / consumptionQty, entry.JournalEntryId, item.ItemName, ct);
    }

    // ---------------------------------------------------------------
    // Issue from central inventory to a job (issued = consumed by default)
    // ---------------------------------------------------------------

    public async Task<(MaterialTransactionResponse Out, MaterialTransactionResponse In)> IssueToJobAsync(
        MaterialIssueToJobRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var item = await GetItemOrThrowAsync(conn, request.ItemId);
        var job = await GetJobOrThrowAsync(conn, request.JobId);
        var consumptionQty = request.DeliveryQty * item.ConversionFactor;
        var unitCost = request.TotalCost / consumptionQty;

        var wipAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1500");
        var inventoryAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1300");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Stock Transfer");

        var lines = new List<JournalEntryLineRequest>
        {
            new(wipAccountId, job.BranchId, job.CostCenterId, request.JobId, null, request.TotalCost, 0, $"{item.ItemName} issued to {job.JobCode}"),
            new(inventoryAccountId, job.BranchId, null, null, null, 0, request.TotalCost, $"{item.ItemName} issued out of inventory"),
        };

        var entry = await CreateAndPostAsync(job.BranchId, request.PeriodId, transactionTypeId, request.TransactionDate,
            request.Narration ?? $"Issue {item.ItemName} to job {job.JobCode}", lines, userId, ct);

        var wipLine = entry.Lines.First(l => l.AccountId == wipAccountId);
        var inventoryLine = entry.Lines.First(l => l.AccountId == inventoryAccountId);

        var outTxn = await RecordMaterialTransactionAsync(conn, inventoryLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, job.BranchId, costCenterId: null, jobId: null, "IssueToJob", qtyIn: 0, qtyOut: consumptionQty, unitCost, entry.JournalEntryId, item.ItemName, ct);
        var inTxn = await RecordMaterialTransactionAsync(conn, wipLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, job.BranchId, job.CostCenterId, request.JobId, "IssueToJob", qtyIn: consumptionQty, qtyOut: 0, unitCost, entry.JournalEntryId, item.ItemName, ct);

        return (outTxn, inTxn);
    }

    // ---------------------------------------------------------------
    // Return from a job back to central inventory (reverses the consumption)
    // ---------------------------------------------------------------

    public async Task<(MaterialTransactionResponse Out, MaterialTransactionResponse In)> ReturnFromJobAsync(
        MaterialReturnFromJobRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var item = await GetItemOrThrowAsync(conn, request.ItemId);
        var job = await GetJobOrThrowAsync(conn, request.JobId);
        var consumptionQty = request.DeliveryQty * item.ConversionFactor;
        var unitCost = request.TotalCost / consumptionQty;

        var wipAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1500");
        var inventoryAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1300");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Stock Transfer");

        var lines = new List<JournalEntryLineRequest>
        {
            new(inventoryAccountId, job.BranchId, null, null, null, request.TotalCost, 0, $"{item.ItemName} returned to inventory"),
            new(wipAccountId, job.BranchId, job.CostCenterId, request.JobId, null, 0, request.TotalCost, $"{item.ItemName} returned from {job.JobCode}"),
        };

        var entry = await CreateAndPostAsync(job.BranchId, request.PeriodId, transactionTypeId, request.TransactionDate,
            request.Narration ?? $"Return {item.ItemName} from job {job.JobCode}", lines, userId, ct);

        var inventoryLine = entry.Lines.First(l => l.AccountId == inventoryAccountId);
        var wipLine = entry.Lines.First(l => l.AccountId == wipAccountId);

        var outTxn = await RecordMaterialTransactionAsync(conn, wipLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, job.BranchId, job.CostCenterId, request.JobId, "ReturnFromJob", qtyIn: 0, qtyOut: consumptionQty, unitCost, entry.JournalEntryId, item.ItemName, ct);
        var inTxn = await RecordMaterialTransactionAsync(conn, inventoryLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, job.BranchId, costCenterId: null, jobId: null, "ReturnFromJob", qtyIn: consumptionQty, qtyOut: 0, unitCost, entry.JournalEntryId, item.ItemName, ct);

        return (outTxn, inTxn);
    }

    // ---------------------------------------------------------------
    // Transfer between two jobs directly (material was already "consumed";
    // this simply reallocates the cost -- and, if the jobs are at different
    // branches or cost centers, exercises the line-level overrides).
    // ---------------------------------------------------------------

    public async Task<(MaterialTransactionResponse Out, MaterialTransactionResponse In)> TransferBetweenJobsAsync(
        MaterialTransferBetweenJobsRequest request, int userId, CancellationToken ct = default)
    {
        if (request.FromJobId == request.ToJobId)
            throw new ValidationException("FromJobId and ToJobId must be different jobs.");

        using var conn = await _db.OpenConnectionAsync(ct);
        var item = await GetItemOrThrowAsync(conn, request.ItemId);
        var fromJob = await GetJobOrThrowAsync(conn, request.FromJobId);
        var toJob = await GetJobOrThrowAsync(conn, request.ToJobId);
        var consumptionQty = request.DeliveryQty * item.ConversionFactor;
        var unitCost = request.TotalCost / consumptionQty;

        var wipAccountId = await JobService.GetAccountIdByCodeAsync(conn, "1500");
        var transactionTypeId = await JobService.GetTransactionTypeIdAsync(conn, "Stock Transfer");

        // Header branch is the initiating (from) branch; the "to" line carries
        // its own branch/cost-center override if the receiving job differs.
        var lines = new List<JournalEntryLineRequest>
        {
            new(wipAccountId, toJob.BranchId, toJob.CostCenterId, request.ToJobId, null, request.TotalCost, 0, $"{item.ItemName} received from job {fromJob.JobCode}"),
            new(wipAccountId, fromJob.BranchId, fromJob.CostCenterId, request.FromJobId, null, 0, request.TotalCost, $"{item.ItemName} forwarded to job {toJob.JobCode}"),
        };

        var entry = await CreateAndPostAsync(fromJob.BranchId, request.PeriodId, transactionTypeId, request.TransactionDate,
            request.Narration ?? $"Transfer {item.ItemName}: job {fromJob.JobCode} -> job {toJob.JobCode}", lines, userId, ct);

        var toLine = entry.Lines.First(l => l.JobId == request.ToJobId);
        var fromLine = entry.Lines.First(l => l.JobId == request.FromJobId);

        var outTxn = await RecordMaterialTransactionAsync(conn, fromLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, fromJob.BranchId, fromJob.CostCenterId, request.FromJobId, "TransferBetweenJobs", qtyIn: 0, qtyOut: consumptionQty, unitCost, entry.JournalEntryId, item.ItemName, ct);
        var inTxn = await RecordMaterialTransactionAsync(conn, toLine.JournalEntryLineId, request.TransactionDate,
            request.ItemId, toJob.BranchId, toJob.CostCenterId, request.ToJobId, "TransferBetweenJobs", qtyIn: consumptionQty, qtyOut: 0, unitCost, entry.JournalEntryId, item.ItemName, ct);

        return (outTxn, inTxn);
    }

    // ---------------------------------------------------------------
    // Stock balance
    // ---------------------------------------------------------------

    public async Task<IReadOnlyList<ItemStockBalance>> GetStockBalanceAsync(int itemId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var item = await conn.QuerySingleOrDefaultAsync(
            @"SELECT i.ItemName, du.UOMCode AS DeliveryUOMCode, cu.UOMCode AS ConsumptionUOMCode, i.ConversionFactor
              FROM Items i
              JOIN UnitsOfMeasure du ON du.UOMId = i.DeliveryUOMId
              JOIN UnitsOfMeasure cu ON cu.UOMId = i.ConsumptionUOMId
              WHERE i.ItemId = @itemId", new { itemId });
        if (item is null) throw NotFoundException.For("Item", itemId);

        var rows = await conn.QueryAsync(
            @"SELECT mt.BranchId, mt.CostCenterId, mt.JobId, j.JobName, SUM(mt.QtyIn - mt.QtyOut) AS Balance
              FROM MaterialTransactions mt
              LEFT JOIN Jobs j ON j.JobId = mt.JobId
              WHERE mt.ItemId = @itemId
              GROUP BY mt.BranchId, mt.CostCenterId, mt.JobId, j.JobName
              HAVING SUM(mt.QtyIn - mt.QtyOut) <> 0",
            new { itemId });

        return rows.Select(r => new ItemStockBalance(
            itemId, (string)item.ItemName, (int?)r.BranchId, (int?)r.CostCenterId, (int?)r.JobId, (string?)r.JobName,
            (decimal)r.Balance, (decimal)r.Balance / (decimal)item.ConversionFactor,
            (string)item.ConsumptionUOMCode, (string)item.DeliveryUOMCode)).ToList();
    }

    // ---------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------

    private async Task<JournalEntryResponse> CreateAndPostAsync(int branchId, int periodId, int transactionTypeId,
        DateOnly entryDate, string narration, List<JournalEntryLineRequest> lines, int userId, CancellationToken ct)
    {
        var createRequest = new JournalEntryCreateRequest(branchId, periodId, transactionTypeId, entryDate, null, narration, lines);
        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        return await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);
    }

    private static async Task<MaterialTransactionResponse> RecordMaterialTransactionAsync(
        System.Data.IDbConnection conn, int journalEntryLineId, DateOnly transactionDate, int itemId, int branchId,
        int? costCenterId, int? jobId, string transactionType, decimal qtyIn, decimal qtyOut, decimal unitCost, int journalEntryId,
        string itemName, CancellationToken ct)
    {
        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO MaterialTransactions (JournalEntryLineId, TransactionDate, ItemId, BranchId, CostCenterId, JobId, TransactionType, QtyIn, QtyOut, UnitCost)
              VALUES (@journalEntryLineId, @transactionDate, @itemId, @branchId, @costCenterId, @jobId, @transactionType, @qtyIn, @qtyOut, @unitCost);
              SELECT CAST(SCOPE_IDENTITY() AS INT);",
            new { journalEntryLineId, transactionDate, itemId, branchId, costCenterId, jobId, transactionType, qtyIn, qtyOut, unitCost });

        string? jobName = null;
        string? costCenterName = null;
        if (jobId is not null)
            jobName = await conn.QuerySingleOrDefaultAsync<string>("SELECT JobName FROM Jobs WHERE JobId = @jobId", new { jobId });
        if (costCenterId is not null)
            costCenterName = await conn.QuerySingleOrDefaultAsync<string>("SELECT CostCenterName FROM CostCenters WHERE CostCenterId = @costCenterId", new { costCenterId });

        return new MaterialTransactionResponse(newId, journalEntryId, journalEntryLineId, transactionType,
            itemId, itemName, branchId, costCenterId, costCenterName, jobId, jobName, qtyIn, qtyOut, unitCost, transactionDate);
    }

    private static async Task<Item> GetItemOrThrowAsync(System.Data.IDbConnection conn, int itemId)
    {
        var item = await conn.QuerySingleOrDefaultAsync<Item>("SELECT * FROM Items WHERE ItemId = @itemId AND IsActive = 1", new { itemId });
        return item ?? throw NotFoundException.For("Item", itemId);
    }

    private static async Task<Job> GetJobOrThrowAsync(System.Data.IDbConnection conn, int jobId)
    {
        var job = await conn.QuerySingleOrDefaultAsync<Job>("SELECT * FROM Jobs WHERE JobId = @jobId", new { jobId });
        if (job is null) throw NotFoundException.For("Job", jobId);
        if (job.Status != "Open") throw new ConflictException($"Job '{job.JobCode}' is {job.Status.ToLowerInvariant()}; materials cannot be posted against it.");
        return job;
    }
}
