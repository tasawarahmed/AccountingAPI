namespace AccountingApi.Dtos;

public record CostCenterCreateRequest(int BranchId, string CostCenterCode, string CostCenterName);

/// <summary>Partial update -- see BranchUpdateRequest (AdminDtos.cs) for the omitted-vs-null rule.</summary>
public record CostCenterUpdateRequest(string? CostCenterName, bool? IsActive);

public record CostCenterResponse(int CostCenterId, int BranchId, string BranchName,
    string CostCenterCode, string CostCenterName, bool IsActive);
