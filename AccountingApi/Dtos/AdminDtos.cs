namespace AccountingApi.Dtos;

// ---------------- Branches ----------------

public record BranchCreateRequest(string BranchCode, string BranchName, string? Address, string? Email,
    string? ContactPerson, string? ContactNumber, bool IsHeadOffice);

public record BranchUpdateRequest(string BranchName, string? Address, string? Email,
    string? ContactPerson, string? ContactNumber, bool IsActive);

public record BranchResponse(int BranchId, string BranchCode, string BranchName, string? Address, string? Email,
    string? ContactPerson, string? ContactNumber, bool IsHeadOffice, bool IsActive);

// ---------------- Parties ----------------

public record PartyCreateRequest(string PartyName, string PartyType, string? Address, string? Email, string? ContactNumber);

public record PartyUpdateRequest(string PartyName, string? Address, string? Email, string? ContactNumber, bool IsActive);

public record PartyResponse(int PartyId, string PartyName, string PartyType, string? Address, string? Email,
    string? ContactNumber, bool IsActive);

// ---------------- Users ----------------

public record UserCreateRequest(string Username, string Email, string Password, string FullName, int? DefaultBranchId);

public record UserUpdateRequest(string FullName, int? DefaultBranchId, bool IsActive);

public record ChangePasswordRequest(string CurrentPassword, string NewPassword);

public record UserResponse(int UserId, string Username, string Email, string FullName, int? DefaultBranchId,
    bool IsActive, DateTime? LastLoginAt, IReadOnlyList<UserRoleResponse> Roles);

public record AssignRoleRequest(int RoleId, int? BranchId, int? CostCenterId);

public record UserRoleResponse(int UserRoleId, int RoleId, string RoleName, int? BranchId, string? BranchName,
    int? CostCenterId, string? CostCenterName);

// ---------------- Roles & Permissions ----------------

public record RoleCreateRequest(string RoleName, string? Description);

public record RoleUpdateRequest(string RoleName, string? Description);

public record RoleResponse(int RoleId, string RoleName, string? Description, bool IsSystemRole,
    IReadOnlyList<string> PermissionCodes);

public record PermissionResponse(int PermissionId, string PermissionCode, string Module, string? Description);

public record SetRolePermissionsRequest(IReadOnlyList<int> PermissionIds);
