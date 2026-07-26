using AccountingApi.Common;
using AccountingApi.Data;
using AccountingApi.Dtos;
using AccountingApi.Security;
using Dapper;

namespace AccountingApi.Services;

// =====================================================================
// Branches
// =====================================================================

public interface IBranchService
{
    Task<IReadOnlyList<BranchResponse>> ListAsync(CancellationToken ct = default);
    Task<BranchResponse> GetAsync(int branchId, CancellationToken ct = default);
    Task<BranchResponse> CreateAsync(BranchCreateRequest request, CancellationToken ct = default);
    Task<BranchResponse> UpdateAsync(int branchId, BranchUpdateRequest request, CancellationToken ct = default);
}

public class BranchService : IBranchService
{
    private readonly IDbConnectionFactory _db;
    public BranchService(IDbConnectionFactory db) => _db = db;

    private const string SelectSql = @"
        SELECT BranchId, BranchCode, BranchName, Address, Email, ContactPerson, ContactNumber, IsHeadOffice, IsActive
        FROM Branches";

    public async Task<IReadOnlyList<BranchResponse>> ListAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<BranchResponse>($"{SelectSql} ORDER BY BranchName");
        return rows.ToList();
    }

    public async Task<BranchResponse> GetAsync(int branchId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<BranchResponse>($"{SelectSql} WHERE BranchId = @branchId", new { branchId });
        return row ?? throw NotFoundException.For("Branch", branchId);
    }

    public async Task<BranchResponse> CreateAsync(BranchCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var companyId = await conn.QuerySingleAsync<int>("SELECT TOP 1 CompanyId FROM Company");

        var codeExists = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM Branches WHERE CompanyId = @companyId AND BranchCode = @BranchCode",
            new { companyId, request.BranchCode });
        if (codeExists > 0) throw new ConflictException($"Branch code '{request.BranchCode}' is already in use.");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Branches (CompanyId, BranchCode, BranchName, Address, Email, ContactPerson, ContactNumber, IsHeadOffice)
              OUTPUT INSERTED.BranchId
              VALUES (@companyId, @BranchCode, @BranchName, @Address, @Email, @ContactPerson, @ContactNumber, @IsHeadOffice)",
            new { companyId, request.BranchCode, request.BranchName, request.Address, request.Email,
                  request.ContactPerson, request.ContactNumber, request.IsHeadOffice });

        return await GetAsync(newId, ct);
    }

    public async Task<BranchResponse> UpdateAsync(int branchId, BranchUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE Branches SET
                     BranchName = COALESCE(@BranchName, BranchName),
                     Address = COALESCE(@Address, Address),
                     Email = COALESCE(@Email, Email),
                     ContactPerson = COALESCE(@ContactPerson, ContactPerson),
                     ContactNumber = COALESCE(@ContactNumber, ContactNumber),
                     IsActive = COALESCE(@IsActive, IsActive)
              WHERE BranchId = @branchId",
            new { branchId, request.BranchName, request.Address, request.Email,
                  request.ContactPerson, request.ContactNumber, request.IsActive });

        if (rows == 0) throw NotFoundException.For("Branch", branchId);
        return await GetAsync(branchId, ct);
    }
}

// =====================================================================
// Cost Centers
// =====================================================================

public interface ICostCenterService
{
    Task<IReadOnlyList<CostCenterResponse>> ListAsync(int? branchId, CancellationToken ct = default);
    Task<CostCenterResponse> GetAsync(int costCenterId, CancellationToken ct = default);
    Task<CostCenterResponse> CreateAsync(CostCenterCreateRequest request, CancellationToken ct = default);
    Task<CostCenterResponse> UpdateAsync(int costCenterId, CostCenterUpdateRequest request, CancellationToken ct = default);
}

public class CostCenterService : ICostCenterService
{
    private readonly IDbConnectionFactory _db;
    public CostCenterService(IDbConnectionFactory db) => _db = db;

    private const string SelectSql = @"
        SELECT cc.CostCenterId, cc.BranchId, b.BranchName, cc.CostCenterCode, cc.CostCenterName, cc.IsActive
        FROM CostCenters cc
        JOIN Branches b ON b.BranchId = cc.BranchId";

    public async Task<IReadOnlyList<CostCenterResponse>> ListAsync(int? branchId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var sql = branchId is null ? $"{SelectSql} ORDER BY b.BranchName, cc.CostCenterName"
                                    : $"{SelectSql} WHERE cc.BranchId = @branchId ORDER BY cc.CostCenterName";
        var rows = await conn.QueryAsync<CostCenterResponse>(sql, new { branchId });
        return rows.ToList();
    }

    public async Task<CostCenterResponse> GetAsync(int costCenterId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<CostCenterResponse>(
            $"{SelectSql} WHERE cc.CostCenterId = @costCenterId", new { costCenterId });
        return row ?? throw NotFoundException.For("CostCenter", costCenterId);
    }

    public async Task<CostCenterResponse> CreateAsync(CostCenterCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var branchExists = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM Branches WHERE BranchId = @BranchId AND IsActive = 1", request);
        if (branchExists == 0) throw new ValidationException($"Branch {request.BranchId} does not exist or is inactive.");

        var codeExists = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM CostCenters WHERE BranchId = @BranchId AND CostCenterCode = @CostCenterCode", request);
        if (codeExists > 0) throw new ConflictException($"Cost center code '{request.CostCenterCode}' already exists at this branch.");

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO CostCenters (BranchId, CostCenterCode, CostCenterName)
              OUTPUT INSERTED.CostCenterId
              VALUES (@BranchId, @CostCenterCode, @CostCenterName)",
            request);

        return await GetAsync(newId, ct);
    }

    public async Task<CostCenterResponse> UpdateAsync(int costCenterId, CostCenterUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE CostCenters SET
                     CostCenterName = COALESCE(@CostCenterName, CostCenterName),
                     IsActive = COALESCE(@IsActive, IsActive)
              WHERE CostCenterId = @costCenterId",
            new { costCenterId, request.CostCenterName, request.IsActive });

        if (rows == 0) throw NotFoundException.For("CostCenter", costCenterId);
        return await GetAsync(costCenterId, ct);
    }
}

// =====================================================================
// Parties
// =====================================================================

public interface IPartyService
{
    Task<IReadOnlyList<PartyResponse>> ListAsync(string? partyType, CancellationToken ct = default);
    Task<PartyResponse> GetAsync(int partyId, CancellationToken ct = default);
    Task<PartyResponse> CreateAsync(PartyCreateRequest request, CancellationToken ct = default);
    Task<PartyResponse> UpdateAsync(int partyId, PartyUpdateRequest request, CancellationToken ct = default);
}

public class PartyService : IPartyService
{
    private static readonly string[] ValidTypes = { "Customer", "Vendor", "Employee", "Other" };
    private readonly IDbConnectionFactory _db;
    public PartyService(IDbConnectionFactory db) => _db = db;

    private const string SelectSql = "SELECT PartyId, PartyName, PartyType, Address, Email, ContactNumber, IsActive FROM Parties";

    public async Task<IReadOnlyList<PartyResponse>> ListAsync(string? partyType, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var sql = partyType is null ? $"{SelectSql} ORDER BY PartyName" : $"{SelectSql} WHERE PartyType = @partyType ORDER BY PartyName";
        var rows = await conn.QueryAsync<PartyResponse>(sql, new { partyType });
        return rows.ToList();
    }

    public async Task<PartyResponse> GetAsync(int partyId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var row = await conn.QuerySingleOrDefaultAsync<PartyResponse>($"{SelectSql} WHERE PartyId = @partyId", new { partyId });
        return row ?? throw NotFoundException.For("Party", partyId);
    }

    public async Task<PartyResponse> CreateAsync(PartyCreateRequest request, CancellationToken ct = default)
    {
        if (!ValidTypes.Contains(request.PartyType))
            throw new ValidationException($"PartyType must be one of: {string.Join(", ", ValidTypes)}.");

        using var conn = await _db.OpenConnectionAsync(ct);
        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Parties (PartyName, PartyType, Address, Email, ContactNumber)
              OUTPUT INSERTED.PartyId
              VALUES (@PartyName, @PartyType, @Address, @Email, @ContactNumber)",
            request);

        return await GetAsync(newId, ct);
    }

    public async Task<PartyResponse> UpdateAsync(int partyId, PartyUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE Parties SET
                     PartyName = COALESCE(@PartyName, PartyName),
                     Address = COALESCE(@Address, Address),
                     Email = COALESCE(@Email, Email),
                     ContactNumber = COALESCE(@ContactNumber, ContactNumber),
                     IsActive = COALESCE(@IsActive, IsActive)
              WHERE PartyId = @partyId",
            new { partyId, request.PartyName, request.Address, request.Email, request.ContactNumber, request.IsActive });

        if (rows == 0) throw NotFoundException.For("Party", partyId);
        return await GetAsync(partyId, ct);
    }
}

// =====================================================================
// Roles & Permissions
// =====================================================================

public interface IRoleService
{
    Task<IReadOnlyList<PermissionResponse>> ListPermissionsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<RoleResponse>> ListRolesAsync(CancellationToken ct = default);
    Task<RoleResponse> GetRoleAsync(int roleId, CancellationToken ct = default);
    Task<RoleResponse> CreateRoleAsync(RoleCreateRequest request, CancellationToken ct = default);
    Task<RoleResponse> UpdateRoleAsync(int roleId, RoleUpdateRequest request, CancellationToken ct = default);
    Task<RoleResponse> SetRolePermissionsAsync(int roleId, SetRolePermissionsRequest request, CancellationToken ct = default);
}

public class RoleService : IRoleService
{
    private readonly IDbConnectionFactory _db;
    public RoleService(IDbConnectionFactory db) => _db = db;

    public async Task<IReadOnlyList<PermissionResponse>> ListPermissionsAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.QueryAsync<PermissionResponse>(
            "SELECT PermissionId, PermissionCode, Module, Description FROM Permissions ORDER BY Module, PermissionCode");
        return rows.ToList();
    }

    public async Task<IReadOnlyList<RoleResponse>> ListRolesAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var roles = (await conn.QueryAsync<Role>("SELECT * FROM Roles ORDER BY RoleName")).ToList();
        var result = new List<RoleResponse>();
        foreach (var role in roles)
            result.Add(await ToResponseAsync(conn, role));
        return result;
    }

    public async Task<RoleResponse> GetRoleAsync(int roleId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var role = await conn.QuerySingleOrDefaultAsync<Role>("SELECT * FROM Roles WHERE RoleId = @roleId", new { roleId });
        if (role is null) throw NotFoundException.For("Role", roleId);
        return await ToResponseAsync(conn, role);
    }

    public async Task<RoleResponse> CreateRoleAsync(RoleCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var newId = await conn.QuerySingleAsync<int>(
            "INSERT INTO Roles (RoleName, Description) OUTPUT INSERTED.RoleId VALUES (@RoleName, @Description)", request);
        return await GetRoleAsync(newId, ct);
    }

    public async Task<RoleResponse> UpdateRoleAsync(int roleId, RoleUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var role = await conn.QuerySingleOrDefaultAsync<Role>("SELECT * FROM Roles WHERE RoleId = @roleId", new { roleId });
        if (role is null) throw NotFoundException.For("Role", roleId);
        if (role.IsSystemRole) throw new ConflictException("Built-in system roles cannot be renamed or redescribed.");

        await conn.ExecuteAsync(
            @"UPDATE Roles SET
                     RoleName = COALESCE(@RoleName, RoleName),
                     Description = COALESCE(@Description, Description)
              WHERE RoleId = @roleId",
            new { roleId, request.RoleName, request.Description });
        return await GetRoleAsync(roleId, ct);
    }

    public async Task<RoleResponse> SetRolePermissionsAsync(int roleId, SetRolePermissionsRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var role = await conn.QuerySingleOrDefaultAsync<Role>("SELECT * FROM Roles WHERE RoleId = @roleId", new { roleId });
        if (role is null) throw NotFoundException.For("Role", roleId);

        using var transaction = conn.BeginTransaction();
        try
        {
            await conn.ExecuteAsync("DELETE FROM RolePermissions WHERE RoleId = @roleId", new { roleId }, transaction);
            foreach (var permissionId in request.PermissionIds.Distinct())
            {
                await conn.ExecuteAsync(
                    "INSERT INTO RolePermissions (RoleId, PermissionId) VALUES (@roleId, @permissionId)",
                    new { roleId, permissionId }, transaction);
            }
            transaction.Commit();
        }
        catch
        {
            transaction.Rollback();
            throw;
        }

        return await GetRoleAsync(roleId, ct);
    }

    private static async Task<RoleResponse> ToResponseAsync(System.Data.IDbConnection conn, Role role)
    {
        var permissionCodes = (await conn.QueryAsync<string>(
            @"SELECT p.PermissionCode FROM RolePermissions rp
              JOIN Permissions p ON p.PermissionId = rp.PermissionId
              WHERE rp.RoleId = @RoleId ORDER BY p.PermissionCode",
            new { role.RoleId })).ToList();

        return new RoleResponse(role.RoleId, role.RoleName, role.Description, role.IsSystemRole, permissionCodes);
    }
}

// =====================================================================
// Users
// =====================================================================

public interface IUserService
{
    Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken ct = default);
    Task<UserResponse> GetAsync(int userId, CancellationToken ct = default);
    Task<UserResponse> CreateAsync(UserCreateRequest request, CancellationToken ct = default);
    Task<UserResponse> UpdateAsync(int userId, UserUpdateRequest request, CancellationToken ct = default);
    Task ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken ct = default);
    Task<UserResponse> AssignRoleAsync(int userId, AssignRoleRequest request, CancellationToken ct = default);
    Task RemoveRoleAsync(int userId, int userRoleId, CancellationToken ct = default);
}

public class UserService : IUserService
{
    private readonly IDbConnectionFactory _db;
    public UserService(IDbConnectionFactory db) => _db = db;

    public async Task<IReadOnlyList<UserResponse>> ListAsync(CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var users = (await conn.QueryAsync<User>("SELECT * FROM Users ORDER BY Username")).ToList();
        var result = new List<UserResponse>();
        foreach (var user in users)
            result.Add(await ToResponseAsync(conn, user));
        return result;
    }

    public async Task<UserResponse> GetAsync(int userId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var user = await conn.QuerySingleOrDefaultAsync<User>("SELECT * FROM Users WHERE UserId = @userId", new { userId });
        if (user is null) throw NotFoundException.For("User", userId);
        return await ToResponseAsync(conn, user);
    }

    public async Task<UserResponse> CreateAsync(UserCreateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var exists = await conn.QuerySingleAsync<int>(
            "SELECT COUNT(1) FROM Users WHERE Username = @Username OR Email = @Email",
            new { request.Username, request.Email });
        if (exists > 0) throw new ConflictException("A user with that username or email already exists.");

        var (hash, salt) = PasswordHasher.HashPassword(request.Password);

        var newId = await conn.QuerySingleAsync<int>(
            @"INSERT INTO Users (Username, Email, PasswordHash, PasswordSalt, FullName, DefaultBranchId)
              OUTPUT INSERTED.UserId
              VALUES (@Username, @Email, @Hash, @Salt, @FullName, @DefaultBranchId)",
            new { request.Username, request.Email, Hash = hash, Salt = salt, request.FullName, request.DefaultBranchId });

        return await GetAsync(newId, ct);
    }

    public async Task<UserResponse> UpdateAsync(int userId, UserUpdateRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            @"UPDATE Users SET
                     FullName = COALESCE(@FullName, FullName),
                     DefaultBranchId = COALESCE(@DefaultBranchId, DefaultBranchId),
                     IsActive = COALESCE(@IsActive, IsActive),
                     UpdatedAt = SYSUTCDATETIME()
              WHERE UserId = @userId",
            new { userId, request.FullName, request.DefaultBranchId, request.IsActive });

        if (rows == 0) throw NotFoundException.For("User", userId);
        return await GetAsync(userId, ct);
    }

    public async Task ChangePasswordAsync(int userId, ChangePasswordRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var user = await conn.QuerySingleOrDefaultAsync<User>("SELECT * FROM Users WHERE UserId = @userId", new { userId });
        if (user is null) throw NotFoundException.For("User", userId);

        if (!PasswordHasher.VerifyPassword(request.CurrentPassword, user.PasswordHash, user.PasswordSalt))
            throw new ValidationException("Current password is incorrect.");

        var (hash, salt) = PasswordHasher.HashPassword(request.NewPassword);
        await conn.ExecuteAsync(
            "UPDATE Users SET PasswordHash = @Hash, PasswordSalt = @Salt, UpdatedAt = SYSUTCDATETIME() WHERE UserId = @userId",
            new { userId, Hash = hash, Salt = salt });
    }

    public async Task<UserResponse> AssignRoleAsync(int userId, AssignRoleRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var userExists = await conn.QuerySingleAsync<int>("SELECT COUNT(1) FROM Users WHERE UserId = @userId", new { userId });
        if (userExists == 0) throw NotFoundException.For("User", userId);

        if (request.CostCenterId is not null && request.BranchId is null)
            throw new ValidationException("A cost-center-scoped role assignment must also specify BranchId.");

        if (request.CostCenterId is not null)
        {
            var costCenterBranchId = await conn.QuerySingleOrDefaultAsync<int?>(
                "SELECT BranchId FROM CostCenters WHERE CostCenterId = @CostCenterId", request);
            if (costCenterBranchId is null) throw NotFoundException.For("CostCenter", request.CostCenterId);
            if (costCenterBranchId != request.BranchId)
                throw new ValidationException("The cost center does not belong to the specified branch.");
        }

        try
        {
            await conn.ExecuteAsync(
                "INSERT INTO UserRoles (UserId, RoleId, BranchId, CostCenterId) VALUES (@userId, @RoleId, @BranchId, @CostCenterId)",
                new { userId, request.RoleId, request.BranchId, request.CostCenterId });
        }
        catch (Microsoft.Data.SqlClient.SqlException ex) when (ex.Number is 2601 or 2627)
        {
            throw new ConflictException("That role (for that scope) is already assigned to this user.");
        }

        return await GetAsync(userId, ct);
    }

    public async Task RemoveRoleAsync(int userId, int userRoleId, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var rows = await conn.ExecuteAsync(
            "DELETE FROM UserRoles WHERE UserRoleId = @userRoleId AND UserId = @userId",
            new { userRoleId, userId });
        if (rows == 0) throw NotFoundException.For("UserRole", userRoleId);
    }

    private static async Task<UserResponse> ToResponseAsync(System.Data.IDbConnection conn, User user)
    {
        var roles = (await conn.QueryAsync<UserRoleResponse>(
            @"SELECT ur.UserRoleId, ur.RoleId, r.RoleName, ur.BranchId, b.BranchName, ur.CostCenterId, cc.CostCenterName
              FROM UserRoles ur
              JOIN Roles r ON r.RoleId = ur.RoleId
              LEFT JOIN Branches b ON b.BranchId = ur.BranchId
              LEFT JOIN CostCenters cc ON cc.CostCenterId = ur.CostCenterId
              WHERE ur.UserId = @UserId",
            new { user.UserId })).ToList();

        return new UserResponse(user.UserId, user.Username, user.Email, user.FullName,
            user.DefaultBranchId, user.IsActive, user.LastLoginAt, roles);
    }
}
