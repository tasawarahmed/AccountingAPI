using System.Data;
using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;

namespace AccountingApi.Services;

public interface IEquipmentService
{
    Task<IReadOnlyList<EquipmentResponse>> ListAsync(CancellationToken ct = default);
    Task<EquipmentResponse> GetAsync(int equipmentId, CancellationToken ct = default);
    Task<EquipmentResponse> CreateAsync(EquipmentCreateRequest request, CancellationToken ct = default);
    Task<EquipmentResponse> UpdateAsync(int equipmentId, EquipmentUpdateRequest request, CancellationToken ct = default);

    Task<EquipmentMovementResponse> StoreInAsync(EquipmentStoreInRequest request, int userId, CancellationToken ct = default);
    Task<(EquipmentMovementResponse Out, EquipmentMovementResponse In)> IssueToJobAsync(EquipmentIssueToJobRequest request, int userId, CancellationToken ct = default);
    Task<(EquipmentMovementResponse Out, EquipmentMovementResponse In)> ReturnToStoreAsync(EquipmentReturnToStoreRequest request, int userId, CancellationToken ct = default);
    Task<(EquipmentMovementResponse Out, EquipmentMovementResponse In)> TransferBetweenJobsAsync(EquipmentTransferBetweenJobsRequest request, int userId, CancellationToken ct = default);

    Task<IReadOnlyList<EquipmentLocationBalance>> GetLocationBalanceAsync(int equipmentId, CancellationToken ct = default);
    Task<IReadOnlyList<EquipmentMovementResponse>> ListMovementsAsync(EquipmentMovementListQuery query, CancellationToken ct = default);
}

public class EquipmentService : IEquipmentService
{
    private readonly IDbConnectionFactory _db;
    public EquipmentService(IDbConnectionFactory db) => _db = db;

    private const string SelectSql = "SELECT EquipmentId, EquipmentCode, EquipmentName, UOM, IsActive FROM Equipment";

    // ---------------------------------------------------------------
    // Masters
    // ---------------------------------------------------------------

    public async Task<IReadOnlyList<EquipmentResponse>> ListAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<EquipmentResponse>($"{SelectSql} ORDER BY EquipmentCode");
        return rows.ToList();
    }

    public async Task<EquipmentResponse> GetAsync(int equipmentId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<EquipmentResponse>($"{SelectSql} WHERE EquipmentId = @equipmentId", new { equipmentId });
        return row ?? throw NotFoundException.For("Equipment", equipmentId);
    }

    public async Task<EquipmentResponse> CreateAsync(EquipmentCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var codeExists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM Equipment WHERE EquipmentCode = @EquipmentCode", request);
        if (codeExists > 0) throw new ConflictException($"Equipment code '{request.EquipmentCode}' is already in use.");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Equipment (EquipmentCode, EquipmentName, UOM)
              OUTPUT INSERTED.EquipmentId
              VALUES (@EquipmentCode, @EquipmentName, @UOM)",
            new { request.EquipmentCode, request.EquipmentName, UOM = request.UOM ?? "Unit" });

        return await GetAsync(newId, ct);
    }

    public async Task<EquipmentResponse> UpdateAsync(int equipmentId, EquipmentUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE Equipment SET
                     EquipmentName = COALESCE(@EquipmentName, EquipmentName),
                     IsActive = COALESCE(@IsActive, IsActive)
              WHERE EquipmentId = @equipmentId",
            new { equipmentId, request.EquipmentName, request.IsActive });

        if (rows == 0) throw NotFoundException.For("Equipment", equipmentId);
        return await GetAsync(equipmentId, ct);
    }

    // ---------------------------------------------------------------
    // Movements
    // ---------------------------------------------------------------
    // Deliberately no journal entry / value posting anywhere below --
    // equipment doesn't change value by changing location. See script0005.sql
    // and the API guide's Equipment section for the reasoning.

    public async Task<EquipmentMovementResponse> StoreInAsync(EquipmentStoreInRequest request, int userId, CancellationToken ct = default)
    {
        if (request.Qty <= 0) throw new ValidationException("Qty must be greater than zero.");
        using var conn = await _db.OpenConnectionAsync(ct);
        var equipment = await GetEquipmentOrThrowAsync(conn, request.EquipmentId);
        await GetActiveBranchOrThrowAsync(conn, request.BranchId);

        return await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            request.BranchId, costCenterId: null, jobId: null, "StoreIn", qtyIn: request.Qty, qtyOut: 0, request.Notes, userId, ct);
    }

    public async Task<(EquipmentMovementResponse Out, EquipmentMovementResponse In)> IssueToJobAsync(
        EquipmentIssueToJobRequest request, int userId, CancellationToken ct = default)
    {
        if (request.Qty <= 0) throw new ValidationException("Qty must be greater than zero.");
        using var conn = await _db.OpenConnectionAsync(ct);
        var equipment = await GetEquipmentOrThrowAsync(conn, request.EquipmentId);
        var job = await GetOpenJobOrThrowAsync(conn, request.JobId);

        var storeBalance = await GetStoreBalanceAsync(conn, request.EquipmentId, job.BranchId);
        if (storeBalance < request.Qty)
            throw new ConflictException($"Only {storeBalance} of '{equipment.EquipmentName}' is currently at the store for this branch -- cannot issue {request.Qty}.");

        var outTxn = await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            job.BranchId, costCenterId: null, jobId: null, "IssueToJob", qtyIn: 0, qtyOut: request.Qty, request.Notes, userId, ct);
        var inTxn = await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            job.BranchId, job.CostCenterId, request.JobId, "IssueToJob", qtyIn: request.Qty, qtyOut: 0, request.Notes, userId, ct);

        return (outTxn, inTxn);
    }

    public async Task<(EquipmentMovementResponse Out, EquipmentMovementResponse In)> ReturnToStoreAsync(
        EquipmentReturnToStoreRequest request, int userId, CancellationToken ct = default)
    {
        if (request.Qty <= 0) throw new ValidationException("Qty must be greater than zero.");
        using var conn = await _db.OpenConnectionAsync(ct);
        var equipment = await GetEquipmentOrThrowAsync(conn, request.EquipmentId);
        var job = await GetJobOrThrowAsync(conn, request.JobId);

        var jobBalance = await GetJobBalanceAsync(conn, request.EquipmentId, request.JobId);
        if (jobBalance < request.Qty)
            throw new ConflictException($"Job '{job.JobCode}' only has {jobBalance} of '{equipment.EquipmentName}' -- cannot return {request.Qty}.");

        var outTxn = await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            job.BranchId, job.CostCenterId, request.JobId, "ReturnToStore", qtyIn: 0, qtyOut: request.Qty, request.Notes, userId, ct);
        var inTxn = await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            job.BranchId, costCenterId: null, jobId: null, "ReturnToStore", qtyIn: request.Qty, qtyOut: 0, request.Notes, userId, ct);

        return (outTxn, inTxn);
    }

    public async Task<(EquipmentMovementResponse Out, EquipmentMovementResponse In)> TransferBetweenJobsAsync(
        EquipmentTransferBetweenJobsRequest request, int userId, CancellationToken ct = default)
    {
        if (request.Qty <= 0) throw new ValidationException("Qty must be greater than zero.");
        if (request.FromJobId == request.ToJobId) throw new ValidationException("FromJobId and ToJobId must be different jobs.");

        using var conn = await _db.OpenConnectionAsync(ct);
        var equipment = await GetEquipmentOrThrowAsync(conn, request.EquipmentId);
        var fromJob = await GetJobOrThrowAsync(conn, request.FromJobId);
        var toJob = await GetOpenJobOrThrowAsync(conn, request.ToJobId);

        var fromBalance = await GetJobBalanceAsync(conn, request.EquipmentId, request.FromJobId);
        if (fromBalance < request.Qty)
            throw new ConflictException($"Job '{fromJob.JobCode}' only has {fromBalance} of '{equipment.EquipmentName}' -- cannot transfer {request.Qty}.");

        var outTxn = await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            fromJob.BranchId, fromJob.CostCenterId, request.FromJobId, "TransferBetweenJobs", qtyIn: 0, qtyOut: request.Qty, request.Notes, userId, ct);
        var inTxn = await RecordMovementAsync(conn, request.EquipmentId, equipment.EquipmentName, request.TransactionDate,
            toJob.BranchId, toJob.CostCenterId, request.ToJobId, "TransferBetweenJobs", qtyIn: request.Qty, qtyOut: 0, request.Notes, userId, ct);

        return (outTxn, inTxn);
    }

    // ---------------------------------------------------------------
    // Queries
    // ---------------------------------------------------------------

    public async Task<IReadOnlyList<EquipmentLocationBalance>> GetLocationBalanceAsync(int equipmentId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var equipment = await conn.QuerySingleOrDefaultAsync<string>("SELECT EquipmentName FROM Equipment WHERE EquipmentId = @equipmentId", new { equipmentId });
        if (equipment is null) throw NotFoundException.For("Equipment", equipmentId);

        var rows = await conn.QueryAsync(
            @"SELECT em.BranchId, em.CostCenterId, em.JobId, j.JobName, SUM(em.QtyIn - em.QtyOut) AS Qty
              FROM EquipmentMovements em
              LEFT JOIN Jobs j ON j.JobId = em.JobId
              WHERE em.EquipmentId = @equipmentId
              GROUP BY em.BranchId, em.CostCenterId, em.JobId, j.JobName
              HAVING SUM(em.QtyIn - em.QtyOut) <> 0",
            new { equipmentId });

        return rows.Select(r => new EquipmentLocationBalance(
            equipmentId, equipment, (int?)r.BranchId, (int?)r.CostCenterId, (int?)r.JobId, (string?)r.JobName, (decimal)r.Qty)).ToList();
    }

    public async Task<IReadOnlyList<EquipmentMovementResponse>> ListMovementsAsync(EquipmentMovementListQuery query, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var sql = @"
            SELECT em.EquipmentMovementId, em.EquipmentId, e.EquipmentName, em.TransactionDate,
                   em.BranchId, em.CostCenterId, em.JobId, j.JobName, em.MovementType, em.QtyIn, em.QtyOut, em.Notes
            FROM EquipmentMovements em
            JOIN Equipment e ON e.EquipmentId = em.EquipmentId
            LEFT JOIN Jobs j ON j.JobId = em.JobId
            WHERE 1 = 1";

        if (query.EquipmentId is not null) sql += " AND em.EquipmentId = @EquipmentId";
        if (query.BranchId is not null) sql += " AND em.BranchId = @BranchId";
        if (query.CostCenterId is not null) sql += " AND em.CostCenterId = @CostCenterId";
        if (query.JobId is not null) sql += " AND em.JobId = @JobId";
        if (query.MovementType is not null) sql += " AND em.MovementType = @MovementType";
        if (query.FromDate is not null) sql += " AND em.TransactionDate >= @FromDate";
        if (query.ToDate is not null) sql += " AND em.TransactionDate <= @ToDate";
        sql += " ORDER BY em.TransactionDate DESC, em.EquipmentMovementId DESC";

        var rows = await conn.QueryAsync<EquipmentMovementResponse>(sql, query);
        return rows.ToList();
    }

    // ---------------------------------------------------------------
    // Shared helpers
    // ---------------------------------------------------------------

    private static async Task<decimal> GetStoreBalanceAsync(IDbConnection conn, int equipmentId, int branchId)
    {
        var balance = await conn.QuerySingleOrDefaultAsync<decimal?>(
            "SELECT SUM(QtyIn - QtyOut) FROM EquipmentMovements WHERE EquipmentId = @equipmentId AND BranchId = @branchId AND JobId IS NULL",
            new { equipmentId, branchId });
        return balance ?? 0;
    }

    private static async Task<decimal> GetJobBalanceAsync(IDbConnection conn, int equipmentId, int jobId)
    {
        var balance = await conn.QuerySingleOrDefaultAsync<decimal?>(
            "SELECT SUM(QtyIn - QtyOut) FROM EquipmentMovements WHERE EquipmentId = @equipmentId AND JobId = @jobId",
            new { equipmentId, jobId });
        return balance ?? 0;
    }

    private static async Task<Equipment> GetEquipmentOrThrowAsync(IDbConnection conn, int equipmentId)
    {
        var equipment = await conn.QuerySingleOrDefaultAsync<Equipment>("SELECT * FROM Equipment WHERE EquipmentId = @equipmentId AND IsActive = 1", new { equipmentId });
        return equipment ?? throw NotFoundException.For("Equipment", equipmentId);
    }

    private static async Task GetActiveBranchOrThrowAsync(IDbConnection conn, int branchId)
    {
        var exists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM Branches WHERE BranchId = @branchId AND IsActive = 1", new { branchId });
        if (exists == 0) throw new ValidationException($"Branch {branchId} does not exist or is inactive.");
    }

    private static async Task<Job> GetJobOrThrowAsync(IDbConnection conn, int jobId)
    {
        var job = await conn.QuerySingleOrDefaultAsync<Job>("SELECT * FROM Jobs WHERE JobId = @jobId", new { jobId });
        return job ?? throw NotFoundException.For("Job", jobId);
    }

    private static async Task<Job> GetOpenJobOrThrowAsync(IDbConnection conn, int jobId)
    {
        var job = await GetJobOrThrowAsync(conn, jobId);
        if (job.Status != "Open") throw new ConflictException($"Job '{job.JobCode}' is {job.Status.ToLowerInvariant()}; equipment cannot be issued or transferred to it.");
        return job;
    }

    private static async Task<EquipmentMovementResponse> RecordMovementAsync(IDbConnection conn, int equipmentId, string equipmentName,
        DateOnly transactionDate, int branchId, int? costCenterId, int? jobId, string movementType,
        decimal qtyIn, decimal qtyOut, string? notes, int userId, CancellationToken ct)
    {
        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO EquipmentMovements (EquipmentId, TransactionDate, BranchId, CostCenterId, JobId, MovementType, QtyIn, QtyOut, Notes, CreatedByUserId)
              VALUES (@equipmentId, @transactionDate, @branchId, @costCenterId, @jobId, @movementType, @qtyIn, @qtyOut, @notes, @userId);
              SELECT CAST(SCOPE_IDENTITY() AS INT);",
            new { equipmentId, transactionDate, branchId, costCenterId, jobId, movementType, qtyIn, qtyOut, notes, userId });

        string? jobName = null;
        if (jobId is not null)
            jobName = await conn.QuerySingleOrDefaultAsync<string>("SELECT JobName FROM Jobs WHERE JobId = @jobId", new { jobId });

        return new EquipmentMovementResponse(newId, equipmentId, equipmentName, transactionDate, branchId, costCenterId, jobId, jobName,
            movementType, qtyIn, qtyOut, notes);
    }
}
