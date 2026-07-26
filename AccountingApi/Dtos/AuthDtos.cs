namespace AccountingApi.Dtos;

public record LoginRequest(string Username, string Password);

public record RefreshRequest(string RefreshToken);

public record LogoutRequest(string RefreshToken);

public record AuthResponse(
    string AccessToken,
    DateTime AccessTokenExpiresAtUtc,
    string RefreshToken,
    DateTime RefreshTokenExpiresAtUtc,
    int UserId,
    string Username,
    string FullName,
    IReadOnlyList<string> Permissions,
    bool HasCompanyWideBranchAccess,
    IReadOnlyList<int> AccessibleBranchIds,
    IReadOnlyList<int> AccessibleCostCenterIds
);
