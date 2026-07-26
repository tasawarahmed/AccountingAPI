using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using Dapper;

namespace AccountingApi.Services;

// =====================================================================
// Chart of Accounts
// =====================================================================

public interface IAccountService
{
    Task<IReadOnlyList<AccountTypeResponse>> ListAccountTypesAsync(CancellationToken ct = default);
    Task<IReadOnlyList<AccountResponse>> ListAsync(CancellationToken ct = default);
    Task<AccountResponse> GetAsync(int accountId, CancellationToken ct = default);
    Task<AccountResponse> CreateAsync(AccountCreateRequest request, CancellationToken ct = default);
    Task<AccountResponse> UpdateAsync(int accountId, AccountUpdateRequest request, CancellationToken ct = default);
}

public class AccountService : IAccountService
{
    private readonly IDbConnectionFactory _db;
    public AccountService(IDbConnectionFactory db) => _db = db;

    private const string SelectSql = @"
        SELECT a.AccountId, a.AccountCode, a.AccountName, a.AccountTypeId, t.TypeName AS AccountTypeName,
               t.NormalBalance, a.ParentAccountId, a.IsControlAccount, a.AllowDirectPosting, a.IsActive
        FROM ChartOfAccounts a
        JOIN AccountTypes t ON t.AccountTypeId = a.AccountTypeId";

    public async Task<IReadOnlyList<AccountTypeResponse>> ListAccountTypesAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AccountTypeResponse>(
            "SELECT AccountTypeId, TypeName, NormalBalance, ReportCategory FROM AccountTypes ORDER BY AccountTypeId");
        return rows.ToList();
    }

    public async Task<IReadOnlyList<AccountResponse>> ListAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<AccountResponse>($"{SelectSql} ORDER BY a.AccountCode");
        return rows.ToList();
    }

    public async Task<AccountResponse> GetAsync(int accountId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<AccountResponse>($"{SelectSql} WHERE a.AccountId = @accountId", new { accountId });
        return row ?? throw NotFoundException.For("Account", accountId);
    }

    public async Task<AccountResponse> CreateAsync(AccountCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var codeExists = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM ChartOfAccounts WHERE AccountCode = @AccountCode", new { request.AccountCode });
        if (codeExists > 0) throw new ConflictException($"Account code '{request.AccountCode}' is already in use.");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO ChartOfAccounts (AccountCode, AccountName, AccountTypeId, ParentAccountId, IsControlAccount, AllowDirectPosting)
              OUTPUT INSERTED.AccountId
              VALUES (@AccountCode, @AccountName, @AccountTypeId, @ParentAccountId, @IsControlAccount, @AllowDirectPosting)",
            request);

        return await GetAsync(newId, ct);
    }

    public async Task<AccountResponse> UpdateAsync(int accountId, AccountUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE ChartOfAccounts SET
                     AccountName = COALESCE(@AccountName, AccountName),
                     IsControlAccount = COALESCE(@IsControlAccount, IsControlAccount),
                     AllowDirectPosting = COALESCE(@AllowDirectPosting, AllowDirectPosting),
                     IsActive = COALESCE(@IsActive, IsActive)
              WHERE AccountId = @accountId",
            new { accountId, request.AccountName, request.IsControlAccount, request.AllowDirectPosting, request.IsActive });

        if (rows == 0) throw NotFoundException.For("Account", accountId);
        return await GetAsync(accountId, ct);
    }
}

// =====================================================================
// Fiscal Years & Accounting Periods
// =====================================================================

public interface IPeriodService
{
    Task<IReadOnlyList<FiscalYearResponse>> ListFiscalYearsAsync(CancellationToken ct = default);
    Task<FiscalYearResponse> CreateFiscalYearAsync(FiscalYearCreateRequest request, CancellationToken ct = default);
    Task<IReadOnlyList<PeriodResponse>> ListPeriodsAsync(int? fiscalYearId, CancellationToken ct = default);
    Task<PeriodResponse> CreatePeriodAsync(PeriodCreateRequest request, CancellationToken ct = default);
    Task<PeriodResponse> ClosePeriodAsync(int periodId, int closedByUserId, CancellationToken ct = default);
}

public class PeriodService : IPeriodService
{
    private readonly IDbConnectionFactory _db;
    public PeriodService(IDbConnectionFactory db) => _db = db;

    public async Task<IReadOnlyList<FiscalYearResponse>> ListFiscalYearsAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<FiscalYearResponse>(
            "SELECT FiscalYearId, YearName, StartDate, EndDate, IsClosed FROM FiscalYears ORDER BY StartDate");
        return rows.ToList();
    }

    public async Task<FiscalYearResponse> CreateFiscalYearAsync(FiscalYearCreateRequest request, CancellationToken ct = default)
    {
        if (request.EndDate <= request.StartDate)
            throw new ValidationException("EndDate must be after StartDate.");

        using var conn = await _db.OpenConnectionAsync(ct);
        var companyId = await conn.QuerySingleAsync<int>("SELECT TOP 1 CompanyId FROM Company");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO FiscalYears (CompanyId, YearName, StartDate, EndDate)
              OUTPUT INSERTED.FiscalYearId
              VALUES (@companyId, @YearName, @StartDate, @EndDate)",
            new { companyId, request.YearName, request.StartDate, request.EndDate });

        return await conn.QuerySingleAsync<FiscalYearResponse>(
            "SELECT FiscalYearId, YearName, StartDate, EndDate, IsClosed FROM FiscalYears WHERE FiscalYearId = @newId",
            new { newId });
    }

    public async Task<IReadOnlyList<PeriodResponse>> ListPeriodsAsync(int? fiscalYearId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        const string sql = @"
            SELECT PeriodId, FiscalYearId, PeriodName, StartDate, EndDate, IsClosed, ClosedBy, ClosedAt
            FROM AccountingPeriods";
        var rows = fiscalYearId is null
            ? await conn.QueryAsync<PeriodResponse>($"{sql} ORDER BY StartDate")
            : await conn.QueryAsync<PeriodResponse>($"{sql} WHERE FiscalYearId = @fiscalYearId ORDER BY StartDate", new { fiscalYearId });
        return rows.ToList();
    }

    public async Task<PeriodResponse> CreatePeriodAsync(PeriodCreateRequest request, CancellationToken ct = default)
    {
        if (request.EndDate <= request.StartDate)
            throw new ValidationException("EndDate must be after StartDate.");

        using var conn = await _db.OpenConnectionAsync(ct);
        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO AccountingPeriods (FiscalYearId, PeriodName, StartDate, EndDate)
              OUTPUT INSERTED.PeriodId
              VALUES (@FiscalYearId, @PeriodName, @StartDate, @EndDate)",
            request);

        return await conn.QuerySingleAsync<PeriodResponse>(
            @"SELECT PeriodId, FiscalYearId, PeriodName, StartDate, EndDate, IsClosed, ClosedBy, ClosedAt
              FROM AccountingPeriods WHERE PeriodId = @newId", new { newId });
    }

    public async Task<PeriodResponse> ClosePeriodAsync(int periodId, int closedByUserId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE AccountingPeriods SET IsClosed = 1, ClosedBy = @closedByUserId, ClosedAt = SYSUTCDATETIME()
              WHERE PeriodId = @periodId AND IsClosed = 0",
            new { periodId, closedByUserId });

        if (rows == 0)
        {
            var exists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM AccountingPeriods WHERE PeriodId = @periodId", new { periodId });
            throw exists == 0 ? NotFoundException.For("Period", periodId) : new ConflictException("Period is already closed.");
        }

        return await conn.QuerySingleAsync<PeriodResponse>(
            @"SELECT PeriodId, FiscalYearId, PeriodName, StartDate, EndDate, IsClosed, ClosedBy, ClosedAt
              FROM AccountingPeriods WHERE PeriodId = @periodId", new { periodId });
    }
}

// =====================================================================
// Jobs (a "job" and a "site" are the same entity)
// =====================================================================

public interface IJobService
{
    Task<IReadOnlyList<JobResponse>> ListAsync(int? branchId, int? costCenterId, string? status, CancellationToken ct = default);
    Task<JobResponse> GetAsync(int jobId, CancellationToken ct = default);
    Task<JobResponse> CreateAsync(JobCreateRequest request, CancellationToken ct = default);
    Task<JobResponse> CloseAsync(int jobId, JobCloseRequest request, int userId, CancellationToken ct = default);
}

public class JobService : IJobService
{
    private readonly IDbConnectionFactory _db;
    private readonly IJournalEntryService _journalEntryService;
    public JobService(IDbConnectionFactory db, IJournalEntryService journalEntryService)
    {
        _db = db;
        _journalEntryService = journalEntryService;
    }

    private const string SelectSql = @"
        SELECT j.JobId, j.JobCode, j.JobName, j.BranchId, b.BranchName, j.CostCenterId, cc.CostCenterName,
               j.ClientId, p.PartyName AS ClientName,
               j.ContractAmount, j.ContractStartDate, j.ContractEndDate, j.Status, j.ClosedDate, j.ClosingEntryId
        FROM Jobs j
        JOIN Branches b ON b.BranchId = j.BranchId
        JOIN CostCenters cc ON cc.CostCenterId = j.CostCenterId
        JOIN Parties p ON p.PartyId = j.ClientId";

    public async Task<IReadOnlyList<JobResponse>> ListAsync(int? branchId, int? costCenterId, string? status, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var sql = SelectSql;
        var conditions = new List<string>();
        if (branchId is not null) conditions.Add("j.BranchId = @branchId");
        if (costCenterId is not null) conditions.Add("j.CostCenterId = @costCenterId");
        if (status is not null) conditions.Add("j.Status = @status");
        if (conditions.Count > 0) sql += " WHERE " + string.Join(" AND ", conditions);
        sql += " ORDER BY j.CreatedAt DESC";

        var rows = await conn.QueryAsync<JobResponse>(sql, new { branchId, costCenterId, status });
        return rows.ToList();
    }

    public async Task<JobResponse> GetAsync(int jobId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<JobResponse>($"{SelectSql} WHERE j.JobId = @jobId", new { jobId });
        return row ?? throw NotFoundException.For("Job", jobId);
    }

    public async Task<JobResponse> CreateAsync(JobCreateRequest request, CancellationToken ct = default)
    {
        if (request.ContractAmount < 0) throw new ValidationException("ContractAmount cannot be negative.");
        if (request.ContractEndDate is not null && request.ContractEndDate <= request.ContractStartDate)
            throw new ValidationException("ContractEndDate must be after ContractStartDate.");

        using var conn = await _db.OpenConnectionAsync(ct);

        var branchId = await conn.QuerySingleOrDefaultAsync<int?>(
            "SELECT BranchId FROM CostCenters WHERE CostCenterId = @CostCenterId AND IsActive = 1", request);
        if (branchId is null) throw new ValidationException($"CostCenter {request.CostCenterId} does not exist or is inactive.");

        var codeExists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM Jobs WHERE JobCode = @JobCode", new { request.JobCode });
        if (codeExists > 0) throw new ConflictException($"Job code '{request.JobCode}' is already in use.");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Jobs (JobCode, JobName, BranchId, CostCenterId, ClientId, ContractAmount, ContractStartDate, ContractEndDate)
              OUTPUT INSERTED.JobId
              VALUES (@JobCode, @JobName, @branchId, @CostCenterId, @ClientId, @ContractAmount, @ContractStartDate, @ContractEndDate)",
            new { request.JobCode, request.JobName, branchId, request.CostCenterId, request.ClientId,
                  request.ContractAmount, request.ContractStartDate, request.ContractEndDate });

        return await GetAsync(newId, ct);
    }

    /// <summary>
    /// Recognizes the job's final profit or loss. Computes accumulated Work
    /// in Progress and Advance from Customer from posted entries tagged to
    /// this job (never from caller-supplied numbers), then posts a single
    /// balanced closing entry: clears the advance, books any contract
    /// shortfall as Accounts Receivable, recognizes the full contract amount
    /// as Job Revenue, and moves accumulated WIP into Cost of Jobs Completed.
    /// The difference between those two becomes the job's profit or loss the
    /// moment this entry posts -- see Design Principles 2.4 in the DB docs.
    /// </summary>
    public async Task<JobResponse> CloseAsync(int jobId, JobCloseRequest request, int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var job = await conn.QuerySingleOrDefaultAsync<Job>("SELECT * FROM Jobs WHERE JobId = @jobId", new { jobId });
        if (job is null) throw NotFoundException.For("Job", jobId);
        if (job.Status != "Open") throw new ConflictException($"Job '{job.JobCode}' is not open (current status: {job.Status}).");

        var wipAccountId = await GetAccountIdByCodeAsync(conn, "1500");
        var advanceAccountId = await GetAccountIdByCodeAsync(conn, "2100");
        var receivableAccountId = await GetAccountIdByCodeAsync(conn, "1200");
        var revenueAccountId = await GetAccountIdByCodeAsync(conn, "4100");
        var costAccountId = await GetAccountIdByCodeAsync(conn, "5100");

        var totalWip = await conn.QuerySingleAsync<decimal>(
            @"SELECT ISNULL(SUM(jel.DebitAmount - jel.CreditAmount), 0)
              FROM JournalEntryLines jel
              JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
              WHERE jel.AccountId = @wipAccountId AND jel.JobId = @jobId AND je.Status = 'Posted'",
            new { wipAccountId, jobId });

        var totalAdvance = await conn.QuerySingleAsync<decimal>(
            @"SELECT ISNULL(SUM(jel.CreditAmount - jel.DebitAmount), 0)
              FROM JournalEntryLines jel
              JOIN JournalEntries je ON je.JournalEntryId = jel.JournalEntryId
              WHERE jel.AccountId = @advanceAccountId AND jel.JobId = @jobId AND je.Status = 'Posted'",
            new { advanceAccountId, jobId });

        var receivable = job.ContractAmount - totalAdvance;
        if (receivable < 0)
            throw new ValidationException(
                $"Advances received (Rs. {totalAdvance:N2}) exceed the contract amount (Rs. {job.ContractAmount:N2}). " +
                "Resolve the overpayment before closing this job.");

        var lines = new List<JournalEntryLineRequest>();
        if (totalAdvance > 0)
            lines.Add(new JournalEntryLineRequest(advanceAccountId, null, job.CostCenterId, jobId, job.ClientId, totalAdvance, 0, "Advance cleared on job closing"));
        if (receivable > 0)
            lines.Add(new JournalEntryLineRequest(receivableAccountId, null, job.CostCenterId, jobId, job.ClientId, receivable, 0, "Contract balance receivable on closing"));
        if (job.ContractAmount > 0)
            lines.Add(new JournalEntryLineRequest(revenueAccountId, null, job.CostCenterId, jobId, job.ClientId, 0, job.ContractAmount, "Revenue recognized on job closing"));
        if (totalWip > 0)
        {
            lines.Add(new JournalEntryLineRequest(costAccountId, null, job.CostCenterId, jobId, null, totalWip, 0, "Cost of completed job recognized on closing"));
            lines.Add(new JournalEntryLineRequest(wipAccountId, null, job.CostCenterId, jobId, null, 0, totalWip, "Work in progress cleared on job closing"));
        }

        if (lines.Count < 2)
            throw new ValidationException("This job has no contract value and no accumulated cost -- nothing to close.");

        var transactionTypeId = await GetTransactionTypeIdAsync(conn, "Job Closing");
        var createRequest = new JournalEntryCreateRequest(
            job.BranchId, request.PeriodId, transactionTypeId, request.ClosedDate, null,
            request.Narration ?? $"Closing entry for job {job.JobCode}", lines);

        var draft = await _journalEntryService.CreateDraftAsync(createRequest, userId, ct);
        var posted = await _journalEntryService.PostAsync(draft.JournalEntryId, userId, ct);

        await conn.ExecuteAsync(
            "UPDATE Jobs SET Status = 'Closed', ClosedDate = @ClosedDate, ClosingEntryId = @EntryId WHERE JobId = @jobId",
            new { request.ClosedDate, EntryId = posted.JournalEntryId, jobId });

        return await GetAsync(jobId, ct);
    }

    internal static async Task<int> GetAccountIdByCodeAsync(System.Data.IDbConnection conn, string accountCode)
    {
        return await conn.QuerySingleOrDefaultAsync<int?>(
            "SELECT AccountId FROM ChartOfAccounts WHERE AccountCode = @accountCode", new { accountCode })
            ?? throw new InvalidOperationException(
                $"Required account code '{accountCode}' was not found in the Chart of Accounts. " +
                "It is expected to exist from the baseline seed data (script0000).");
    }

    internal static async Task<int> GetTransactionTypeIdAsync(System.Data.IDbConnection conn, string typeName)
    {
        return await conn.QuerySingleOrDefaultAsync<int?>(
            "SELECT TransactionTypeId FROM TransactionTypes WHERE TypeName = @typeName", new { typeName })
            ?? throw new InvalidOperationException(
                $"Required transaction type '{typeName}' was not found. It is expected to exist from the baseline seed data.");
    }
}
