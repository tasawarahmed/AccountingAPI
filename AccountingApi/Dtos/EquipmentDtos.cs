namespace AccountingApi.Dtos;

public record EquipmentCreateRequest(string EquipmentCode, string EquipmentName, string? UOM);

/// <summary>Partial update -- see BranchUpdateRequest (AdminDtos.cs) for the omitted-vs-null rule. EquipmentCode is immutable once created.</summary>
public record EquipmentUpdateRequest(string? EquipmentName, bool? IsActive);

public record EquipmentResponse(int EquipmentId, string EquipmentCode, string EquipmentName, string UOM, bool IsActive);

/// <summary>Adds newly-acquired (or returned-from-repair) units into the store at a branch. No monetary side -- see Section on Equipment in the API guide for why.</summary>
public record EquipmentStoreInRequest(int EquipmentId, int BranchId, DateOnly TransactionDate, decimal Qty, string? Notes);

public record EquipmentIssueToJobRequest(int EquipmentId, int JobId, DateOnly TransactionDate, decimal Qty, string? Notes);

public record EquipmentReturnToStoreRequest(int EquipmentId, int JobId, DateOnly TransactionDate, decimal Qty, string? Notes);

public record EquipmentTransferBetweenJobsRequest(int EquipmentId, int FromJobId, int ToJobId, DateOnly TransactionDate, decimal Qty, string? Notes);

public record EquipmentMovementResponse(int EquipmentMovementId, int EquipmentId, string EquipmentName, DateOnly TransactionDate,
    int BranchId, int? CostCenterId, int? JobId, string? JobName, string MovementType, decimal QtyIn, decimal QtyOut, string? Notes);

/// <summary>One row per (branch, cost center, job) where this equipment currently has a nonzero balance -- JobId null means "at the store."</summary>
public record EquipmentLocationBalance(int EquipmentId, string EquipmentName, int? BranchId, int? CostCenterId,
    int? JobId, string? JobName, decimal Qty);

public record EquipmentMovementListQuery(int? EquipmentId, int? BranchId, int? CostCenterId, int? JobId,
    string? MovementType, DateOnly? FromDate, DateOnly? ToDate);
