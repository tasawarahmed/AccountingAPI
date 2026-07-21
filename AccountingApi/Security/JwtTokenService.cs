using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using System.Text;
using AccountingApi.Data;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;

namespace AccountingApi.Security;

public class JwtOptions
{
    public string Issuer { get; set; } = "";
    public string Audience { get; set; } = "";
    public string SigningKey { get; set; } = "";
    public int AccessTokenMinutes { get; set; } = 20;
    public int RefreshTokenDays { get; set; } = 14;
}

public record AccessTokenResult(string Token, DateTime ExpiresAtUtc);

public interface IJwtTokenService
{
    /// <summary>
    /// Builds a signed access token. Permission codes are the union of every
    /// permission the user holds across all their role assignments. Branch
    /// access is either "*" (has at least one company-wide role) or the
    /// explicit set of branch IDs they're scoped to broadly (branch-wide or
    /// company-wide). Cost-center access is the separate, narrower set of
    /// specific cost centers granted via cost-center-scoped role
    /// assignments. All of this is computed once, at login/refresh time, and
    /// rides along in the token -- a role or permission change won't take
    /// effect for a user until their token is refreshed or they log in
    /// again (a deliberate simplicity trade-off; see README - Security model).
    /// </summary>
    AccessTokenResult CreateAccessToken(User user, IReadOnlyCollection<string> permissionCodes,
        IReadOnlyCollection<int> scopedBranchIds, IReadOnlyCollection<int> scopedCostCenterIds, bool hasCompanyWideAccess);

    (string PlainTextToken, byte[] TokenHash) GenerateRefreshToken();

    byte[] HashRefreshToken(string plainTextToken);
}

public class JwtTokenService : IJwtTokenService
{
    private readonly JwtOptions _options;

    public JwtTokenService(IOptions<JwtOptions> options)
    {
        _options = options.Value;
        if (string.IsNullOrWhiteSpace(_options.SigningKey) || Encoding.UTF8.GetByteCount(_options.SigningKey) < 32)
        {
            throw new InvalidOperationException(
                "Jwt:SigningKey is missing or shorter than 32 bytes. Set it via the Jwt__SigningKey " +
                "environment variable or 'dotnet user-secrets set Jwt:SigningKey \"...\"' -- never in " +
                "appsettings.json. See README.md - Configuration & secrets.");
        }
    }

    public AccessTokenResult CreateAccessToken(User user, IReadOnlyCollection<string> permissionCodes,
        IReadOnlyCollection<int> scopedBranchIds, IReadOnlyCollection<int> scopedCostCenterIds, bool hasCompanyWideAccess)
    {
        var claims = new List<Claim>
        {
            new(JwtRegisteredClaimNames.Sub, user.UserId.ToString()),
            new(JwtRegisteredClaimNames.UniqueName, user.Username),
            new(JwtRegisteredClaimNames.Email, user.Email),
            new("full_name", user.FullName),
            new(JwtRegisteredClaimNames.Jti, Guid.NewGuid().ToString("N")),
        };

        if (user.DefaultBranchId.HasValue)
            claims.Add(new Claim("default_branch", user.DefaultBranchId.Value.ToString()));

        foreach (var code in permissionCodes.Distinct())
            claims.Add(new Claim("permission", code));

        if (hasCompanyWideAccess)
            claims.Add(new Claim("branch_access", "*"));
        else
            foreach (var branchId in scopedBranchIds.Distinct())
                claims.Add(new Claim("branch_access", branchId.ToString()));

        // Cost-center access is always the explicit set, even when
        // hasCompanyWideAccess is true -- company-wide already implies every
        // cost center, so ICurrentUser checks HasCompanyWideBranchAccess
        // first and only falls back to this narrower list otherwise.
        foreach (var costCenterId in scopedCostCenterIds.Distinct())
            claims.Add(new Claim("costcenter_access", costCenterId.ToString()));

        var expires = DateTime.UtcNow.AddMinutes(_options.AccessTokenMinutes);
        var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes(_options.SigningKey));
        var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

        var token = new JwtSecurityToken(
            issuer: _options.Issuer,
            audience: _options.Audience,
            claims: claims,
            notBefore: DateTime.UtcNow,
            expires: expires,
            signingCredentials: credentials);

        return new AccessTokenResult(new JwtSecurityTokenHandler().WriteToken(token), expires);
    }

    public (string PlainTextToken, byte[] TokenHash) GenerateRefreshToken()
    {
        var randomBytes = RandomNumberGenerator.GetBytes(64);
        var plainTextToken = Convert.ToBase64String(randomBytes);
        return (plainTextToken, HashRefreshToken(plainTextToken));
    }

    public byte[] HashRefreshToken(string plainTextToken) => SHA256.HashData(Encoding.UTF8.GetBytes(plainTextToken));
}
