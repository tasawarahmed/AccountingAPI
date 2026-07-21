using System.IdentityModel.Tokens.Jwt;
using AccountingApi.Common;

namespace AccountingApi.Security;

public interface ICurrentUser
{
    int UserId { get; }
    string Username { get; }
    bool HasCompanyWideBranchAccess { get; }
    IReadOnlySet<int> AccessibleBranchIds { get; }
    IReadOnlySet<int> AccessibleCostCenterIds { get; }
    IReadOnlySet<string> Permissions { get; }

    bool CanAccessBranch(int branchId);
    bool CanAccessCostCenter(int branchId, int costCenterId);

    /// <summary>Throws ForbiddenException if the current user cannot act on this branch.</summary>
    void EnsureBranchAccess(int branchId);

    /// <summary>
    /// Throws ForbiddenException unless the user has company-wide access,
    /// branch-wide access to branchId, or a cost-center-scoped grant for
    /// this exact costCenterId.
    /// </summary>
    void EnsureCostCenterAccess(int branchId, int costCenterId);
}

public class CurrentUser : ICurrentUser
{
    public int UserId { get; }
    public string Username { get; }
    public bool HasCompanyWideBranchAccess { get; }
    public IReadOnlySet<int> AccessibleBranchIds { get; }
    public IReadOnlySet<int> AccessibleCostCenterIds { get; }
    public IReadOnlySet<string> Permissions { get; }

    public CurrentUser(IHttpContextAccessor accessor)
    {
        var principal = accessor.HttpContext?.User
            ?? throw new InvalidOperationException("ICurrentUser can only be resolved while handling an HTTP request.");

        var subClaim = principal.FindFirst(JwtRegisteredClaimNames.Sub)?.Value
            ?? throw new UnauthorizedAccessException("Token is missing the required 'sub' claim.");
        UserId = int.Parse(subClaim);
        Username = principal.FindFirst(JwtRegisteredClaimNames.UniqueName)?.Value ?? "";

        var branchClaims = principal.FindAll("branch_access").Select(c => c.Value).ToList();
        HasCompanyWideBranchAccess = branchClaims.Contains("*");
        AccessibleBranchIds = branchClaims.Where(v => v != "*").Select(int.Parse).ToHashSet();

        AccessibleCostCenterIds = principal.FindAll("costcenter_access").Select(c => int.Parse(c.Value)).ToHashSet();

        Permissions = principal.FindAll("permission").Select(c => c.Value).ToHashSet();
    }

    public bool CanAccessBranch(int branchId) => HasCompanyWideBranchAccess || AccessibleBranchIds.Contains(branchId);

    public bool CanAccessCostCenter(int branchId, int costCenterId)
        => CanAccessBranch(branchId) || AccessibleCostCenterIds.Contains(costCenterId);

    public void EnsureBranchAccess(int branchId)
    {
        if (!CanAccessBranch(branchId))
            throw ForbiddenException.ForBranch(branchId);
    }

    public void EnsureCostCenterAccess(int branchId, int costCenterId)
    {
        if (!CanAccessCostCenter(branchId, costCenterId))
            throw new ForbiddenException($"You do not have access to cost center {costCenterId}.");
    }
}
