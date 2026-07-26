using AccountingApi.Data;
using AccountingApi.Dtos;
using AccountingApi.Security;
using Dapper;
using Microsoft.Extensions.Options;

namespace AccountingApi.Services;

public interface IAuthService
{
    Task<AuthResponse> LoginAsync(LoginRequest request, string? ipAddress, CancellationToken ct = default);
    Task<AuthResponse> RefreshAsync(RefreshRequest request, string? ipAddress, CancellationToken ct = default);
    Task LogoutAsync(LogoutRequest request, CancellationToken ct = default);
}

public class AuthService : IAuthService
{
    private record RoleAssignment(int RoleId, int? BranchId, int? CostCenterId);
    private record AccessResult(List<string> Permissions, List<int> BranchIds, List<int> CostCenterIds, bool HasCompanyWide);

    private readonly IDbConnectionFactory _db;
    private readonly IJwtTokenService _tokens;
    private readonly JwtOptions _jwtOptions;

    public AuthService(IDbConnectionFactory db, IJwtTokenService tokens, IOptions<JwtOptions> jwtOptions)
    {
        _db = db;
        _tokens = tokens;
        _jwtOptions = jwtOptions.Value;
    }

    public async Task<AuthResponse> LoginAsync(LoginRequest request, string? ipAddress, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);

        var user = await conn.QuerySingleOrDefaultAsync<User>(
            "SELECT * FROM Users WHERE Username = @Username AND IsActive = 1",
            new { request.Username });

        if (user is null || !PasswordHasher.VerifyPassword(request.Password, user.PasswordHash, user.PasswordSalt))
            throw new UnauthorizedAccessException("Invalid username or password.");

        var access = await GetAccessAsync(conn, user.UserId);
        var (response, refreshHash, refreshExpiresAt) = BuildAuthResponse(user, access);

        await conn.ExecuteAsync(
            "INSERT INTO RefreshTokens (UserId, TokenHash, ExpiresAt, CreatedByIp) VALUES (@UserId, @TokenHash, @ExpiresAt, @Ip)",
            new { user.UserId, TokenHash = refreshHash, ExpiresAt = refreshExpiresAt, Ip = ipAddress });

        await conn.ExecuteAsync("UPDATE Users SET LastLoginAt = SYSUTCDATETIME() WHERE UserId = @UserId", new { user.UserId });

        return response;
    }

    public async Task<AuthResponse> RefreshAsync(RefreshRequest request, string? ipAddress, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var hash = _tokens.HashRefreshToken(request.RefreshToken);

        var stored = await conn.QuerySingleOrDefaultAsync<RefreshToken>(
            "SELECT * FROM RefreshTokens WHERE TokenHash = @Hash", new { Hash = hash });

        if (stored is null || stored.RevokedAt is not null || stored.ExpiresAt < DateTime.UtcNow)
            throw new UnauthorizedAccessException("Refresh token is invalid, expired, or has already been used.");

        var user = await conn.QuerySingleOrDefaultAsync<User>(
            "SELECT * FROM Users WHERE UserId = @UserId AND IsActive = 1", new { stored.UserId });
        if (user is null)
            throw new UnauthorizedAccessException("User account is no longer active.");

        // Rotation: the presented token is single-use. Revoke it, issue a fresh pair.
        await conn.ExecuteAsync("UPDATE RefreshTokens SET RevokedAt = SYSUTCDATETIME() WHERE TokenId = @TokenId", new { stored.TokenId });

        var access = await GetAccessAsync(conn, user.UserId);
        var (response, refreshHash, refreshExpiresAt) = BuildAuthResponse(user, access);

        await conn.ExecuteAsync(
            "INSERT INTO RefreshTokens (UserId, TokenHash, ExpiresAt, CreatedByIp) VALUES (@UserId, @TokenHash, @ExpiresAt, @Ip)",
            new { user.UserId, TokenHash = refreshHash, ExpiresAt = refreshExpiresAt, Ip = ipAddress });

        return response;
    }

    public async Task LogoutAsync(LogoutRequest request, CancellationToken ct = default)
    {
        using var conn = await _db.OpenConnectionAsync(ct);
        var hash = _tokens.HashRefreshToken(request.RefreshToken);
        await conn.ExecuteAsync(
            "UPDATE RefreshTokens SET RevokedAt = SYSUTCDATETIME() WHERE TokenHash = @Hash AND RevokedAt IS NULL",
            new { Hash = hash });
    }

    private (AuthResponse Response, byte[] RefreshHash, DateTime RefreshExpiresAt) BuildAuthResponse(User user, AccessResult access)
    {
        var token = _tokens.CreateAccessToken(user, access.Permissions, access.BranchIds, access.CostCenterIds, access.HasCompanyWide);
        var (refreshPlainText, refreshHash) = _tokens.GenerateRefreshToken();
        var refreshExpiresAt = DateTime.UtcNow.AddDays(_jwtOptions.RefreshTokenDays);

        var response = new AuthResponse(
            token.Token, token.ExpiresAtUtc, refreshPlainText, refreshExpiresAt,
            user.UserId, user.Username, user.FullName, access.Permissions, access.HasCompanyWide, access.BranchIds, access.CostCenterIds);

        return (response, refreshHash, refreshExpiresAt);
    }

    private static async Task<AccessResult> GetAccessAsync(System.Data.IDbConnection conn, int userId)
    {
        var roleAssignments = (await conn.QueryAsync<RoleAssignment>(
            "SELECT RoleId, BranchId, CostCenterId FROM UserRoles WHERE UserId = @UserId", new { userId })).ToList();

        var hasCompanyWide = roleAssignments.Any(r => r.BranchId is null);

        // Branch-wide (or broader) access: BranchId set, CostCenterId NOT set.
        // A purely cost-center-scoped assignment does NOT grant branch-wide access --
        // see AccessibleCostCenterIds for that narrower grant instead.
        var branchIds = roleAssignments.Where(r => r.BranchId is not null && r.CostCenterId is null)
            .Select(r => r.BranchId!.Value).Distinct().ToList();

        var costCenterIds = roleAssignments.Where(r => r.CostCenterId is not null)
            .Select(r => r.CostCenterId!.Value).Distinct().ToList();

        var roleIds = roleAssignments.Select(r => r.RoleId).Distinct().ToList();
        if (roleIds.Count == 0)
            return new AccessResult(new List<string>(), branchIds, costCenterIds, hasCompanyWide);

        var permissions = (await conn.QueryAsync<string>(
            @"SELECT DISTINCT p.PermissionCode
              FROM RolePermissions rp
              JOIN Permissions p ON p.PermissionId = rp.PermissionId
              WHERE rp.RoleId IN @RoleIds",
            new { RoleIds = roleIds })).ToList();

        return new AccessResult(permissions, branchIds, costCenterIds, hasCompanyWide);
    }
}
