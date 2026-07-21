namespace AccountingApi.Dtos;

public record CostCenterCreateRequest(int BranchId, string CostCenterCode, string CostCenterName);

public record CostCenterUpdateRequest(string CostCenterName, bool IsActive);

public record CostCenterResponse(int CostCenterId, int BranchId, string BranchName,
    string CostCenterCode, string CostCenterName, bool IsActive);
