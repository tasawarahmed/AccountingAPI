namespace AccountingApi.Dtos;

public record UnitOfMeasureResponse(int UOMId, string UOMCode, string UOMName);

public record ItemCreateRequest(string ItemCode, string ItemName, int DeliveryUOMId, int ConsumptionUOMId, decimal ConversionFactor);

public record ItemResponse(int ItemId, string ItemCode, string ItemName, int DeliveryUOMId, string DeliveryUOMCode,
    int ConsumptionUOMId, string ConsumptionUOMCode, decimal ConversionFactor, bool IsActive);

/// <summary>
/// DeliveryQty is entered in the item's DeliveryUOM (e.g. "40" bags). The
/// service multiplies by Items.ConversionFactor to get the consumption-unit
/// quantity actually stored in MaterialTransactions/costed in the ledger.
/// TotalCost is the total value of this movement (not a per-unit rate) --
/// simpler for callers, and it's what ties directly to the journal line.
/// </summary>
public record MaterialPurchaseRequest(int ItemId, int BranchId, int PeriodId, DateOnly TransactionDate,
    decimal DeliveryQty, decimal TotalCost, int VendorPartyId, string? Narration);

/// <summary>
/// Material bought and delivered straight to a job site -- never sits in a
/// branch's central Inventory at all (e.g. bricks/sand delivered directly to
/// site). Debits Work in Progress directly against Accounts Payable.
/// </summary>
public record MaterialDirectPurchaseForJobRequest(int ItemId, int JobId, int PeriodId, DateOnly TransactionDate,
    decimal DeliveryQty, decimal TotalCost, int VendorPartyId, string? Narration);

public record MaterialIssueToJobRequest(int ItemId, int JobId, int PeriodId, DateOnly TransactionDate,
    decimal DeliveryQty, decimal TotalCost, string? Narration);

public record MaterialReturnFromJobRequest(int ItemId, int JobId, int PeriodId, DateOnly TransactionDate,
    decimal DeliveryQty, decimal TotalCost, string? Narration);

public record MaterialTransferBetweenJobsRequest(int ItemId, int FromJobId, int ToJobId, int PeriodId,
    DateOnly TransactionDate, decimal DeliveryQty, decimal TotalCost, string? Narration);

public record MaterialTransactionResponse(int MaterialTransactionId, int JournalEntryId, int JournalEntryLineId,
    string TransactionType, int ItemId, string ItemName, int BranchId, int? CostCenterId, string? CostCenterName,
    int? JobId, string? JobName, decimal QtyIn, decimal QtyOut, decimal UnitCost, DateOnly TransactionDate);

public record ItemStockBalance(int ItemId, string ItemName, int? BranchId, int? CostCenterId, int? JobId, string? JobName,
    decimal ConsumptionQtyBalance, decimal DeliveryQtyEquivalent, string ConsumptionUOMCode, string DeliveryUOMCode);
