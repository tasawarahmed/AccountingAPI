namespace AccountingApi.Data;

// These map 1:1 to the tables in database/migrations/script0000.sql.
// Property names match column names exactly so Dapper can materialize
// them with zero configuration.

public class Company
{
    public int CompanyId { get; set; }
    public string CompanyName { get; set; } = "";
    public string? RegistrationNo { get; set; }
    public string? TaxId { get; set; }
    public string? Address { get; set; }
    public string BaseCurrency { get; set; } = "PKR";
    public byte FiscalYearStartMonth { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Branch
{
    public int BranchId { get; set; }
    public int CompanyId { get; set; }
    public string BranchCode { get; set; } = "";
    public string BranchName { get; set; } = "";
    public string? Address { get; set; }
    public string? Email { get; set; }
    public string? ContactPerson { get; set; }
    public string? ContactNumber { get; set; }
    public bool IsHeadOffice { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class CostCenter
{
    public int CostCenterId { get; set; }
    public int BranchId { get; set; }
    public string CostCenterCode { get; set; } = "";
    public string CostCenterName { get; set; } = "";
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }

    // Joined/display-only
    public string? BranchName { get; set; }
}

public class User
{
    public int UserId { get; set; }
    public string Username { get; set; } = "";
    public string Email { get; set; } = "";
    public byte[] PasswordHash { get; set; } = Array.Empty<byte>();
    public byte[] PasswordSalt { get; set; } = Array.Empty<byte>();
    public string FullName { get; set; } = "";
    public int? DefaultBranchId { get; set; }
    public bool IsActive { get; set; }
    public DateTime? LastLoginAt { get; set; }
    public DateTime CreatedAt { get; set; }
    public DateTime? UpdatedAt { get; set; }
}

public class Role
{
    public int RoleId { get; set; }
    public string RoleName { get; set; } = "";
    public string? Description { get; set; }
    public bool IsSystemRole { get; set; }
}

public class Permission
{
    public int PermissionId { get; set; }
    public string PermissionCode { get; set; } = "";
    public string Module { get; set; } = "";
    public string? Description { get; set; }
}

public class UserRole
{
    public int UserRoleId { get; set; }
    public int UserId { get; set; }
    public int RoleId { get; set; }
    public int? BranchId { get; set; }
    public int? CostCenterId { get; set; }
    public DateTime CreatedAt { get; set; }

    // Joined/display-only fields populated by specific queries
    public string? RoleName { get; set; }
    public string? BranchName { get; set; }
    public string? CostCenterName { get; set; }
}

public class RefreshToken
{
    public int TokenId { get; set; }
    public int UserId { get; set; }
    public byte[] TokenHash { get; set; } = Array.Empty<byte>();
    public DateTime ExpiresAt { get; set; }
    public DateTime? RevokedAt { get; set; }
    public string? CreatedByIp { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Party
{
    public int PartyId { get; set; }
    public string PartyName { get; set; } = "";
    public string PartyType { get; set; } = "";
    public string? Address { get; set; }
    public string? Email { get; set; }
    public string? ContactNumber { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class AccountType
{
    public int AccountTypeId { get; set; }
    public string TypeName { get; set; } = "";
    public string NormalBalance { get; set; } = "";
    public string ReportCategory { get; set; } = "";
}

public class Account
{
    public int AccountId { get; set; }
    public string AccountCode { get; set; } = "";
    public string AccountName { get; set; } = "";
    public int AccountTypeId { get; set; }
    public int? ParentAccountId { get; set; }
    public bool IsControlAccount { get; set; }
    public bool AllowDirectPosting { get; set; }
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }

    // Joined/display-only
    public string? AccountTypeName { get; set; }
    public string? NormalBalance { get; set; }
}

public class FiscalYear
{
    public int FiscalYearId { get; set; }
    public int CompanyId { get; set; }
    public string YearName { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsClosed { get; set; }
}

public class AccountingPeriod
{
    public int PeriodId { get; set; }
    public int FiscalYearId { get; set; }
    public string PeriodName { get; set; } = "";
    public DateOnly StartDate { get; set; }
    public DateOnly EndDate { get; set; }
    public bool IsClosed { get; set; }
    public int? ClosedBy { get; set; }
    public DateTime? ClosedAt { get; set; }
}

public class TransactionType
{
    public int TransactionTypeId { get; set; }
    public string TypeName { get; set; } = "";
}

public class JournalEntry
{
    public int JournalEntryId { get; set; }
    public string EntryNo { get; set; } = "";
    public int BranchId { get; set; }
    public int PeriodId { get; set; }
    public int TransactionTypeId { get; set; }
    public DateOnly EntryDate { get; set; }
    public string? ReferenceNo { get; set; }
    public string? Narration { get; set; }
    public string Status { get; set; } = "Draft"; // Draft | Posted | Reversed | Void
    public int CreatedBy { get; set; }
    public DateTime CreatedAt { get; set; }
    public int? PostedBy { get; set; }
    public DateTime? PostedAt { get; set; }
    public int? ReversedEntryId { get; set; }
}

public class Job
{
    public int JobId { get; set; }
    public string JobCode { get; set; } = "";
    public string JobName { get; set; } = "";
    public int BranchId { get; set; }
    public int CostCenterId { get; set; }
    public int ClientId { get; set; }
    public decimal ContractAmount { get; set; }
    public DateOnly ContractStartDate { get; set; }
    public DateOnly? ContractEndDate { get; set; }
    public string Status { get; set; } = "Open"; // Open | Closed | Cancelled
    public DateOnly? ClosedDate { get; set; }
    public int? ClosingEntryId { get; set; }
    public DateTime CreatedAt { get; set; }

    // Joined/display-only
    public string? BranchName { get; set; }
    public string? CostCenterName { get; set; }
    public string? ClientName { get; set; }
}

public class JournalEntryLine
{
    public int JournalEntryLineId { get; set; }
    public int JournalEntryId { get; set; }
    public short LineNos { get; set; }
    public int AccountId { get; set; }
    public int? BranchId { get; set; }
    public int? CostCenterId { get; set; }
    public int? JobId { get; set; }
    public int? PartyId { get; set; }
    public decimal DebitAmount { get; set; }
    public decimal CreditAmount { get; set; }
    public string? Description { get; set; }

    // Joined/display-only
    public string? AccountCode { get; set; }
    public string? AccountName { get; set; }
    public string? CostCenterName { get; set; }
    public string? JobName { get; set; }
    public string? PartyName { get; set; }
}

public class UnitOfMeasure
{
    public int UOMId { get; set; }
    public string UOMCode { get; set; } = "";
    public string UOMName { get; set; } = "";
}

public class Item
{
    public int ItemId { get; set; }
    public string ItemCode { get; set; } = "";
    public string ItemName { get; set; } = "";
    public int DeliveryUOMId { get; set; }
    public int ConsumptionUOMId { get; set; }
    public decimal ConversionFactor { get; set; }
    public bool IsActive { get; set; }
}

public class MaterialTransaction
{
    public int MaterialTransactionId { get; set; }
    public int JournalEntryLineId { get; set; }
    public DateOnly TransactionDate { get; set; }
    public int ItemId { get; set; }
    public int BranchId { get; set; }
    public int? CostCenterId { get; set; }
    public int? JobId { get; set; }
    public string TransactionType { get; set; } = "";
    public decimal QtyIn { get; set; }
    public decimal QtyOut { get; set; }
    public decimal UnitCost { get; set; }
}

public class Cheque
{
    public int ChequeId { get; set; }
    public string ChequeNo { get; set; } = "";
    public DateOnly ChequeDate { get; set; }
    public string Direction { get; set; } = ""; // Received | Issued
    public decimal Amount { get; set; }
    public string? DrawnOnBank { get; set; }
    public int PartyId { get; set; }
    public int? CostCenterId { get; set; }
    public int? JobId { get; set; }
    public int BranchId { get; set; }
    public int BankAccountId { get; set; }
    public string Status { get; set; } = "Pending"; // Pending|Deposited|Cleared|Bounced|Cancelled
    public DateOnly IssueOrReceiveDate { get; set; }
    public DateOnly? ClearedDate { get; set; }
    public DateOnly? BouncedDate { get; set; }
    public int InitialJournalEntryId { get; set; }
    public int? ClearingJournalEntryId { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class Equipment
{
    public int EquipmentId { get; set; }
    public string EquipmentCode { get; set; } = "";
    public string EquipmentName { get; set; } = "";
    public string UOM { get; set; } = "Unit";
    public bool IsActive { get; set; }
    public DateTime CreatedAt { get; set; }
}

public class EquipmentMovement
{
    public int EquipmentMovementId { get; set; }
    public int EquipmentId { get; set; }
    public DateOnly TransactionDate { get; set; }
    public int BranchId { get; set; }
    public int? CostCenterId { get; set; }
    public int? JobId { get; set; }
    public string MovementType { get; set; } = ""; // StoreIn|IssueToJob|ReturnToStore|TransferBetweenJobs
    public decimal QtyIn { get; set; }
    public decimal QtyOut { get; set; }
    public string? Notes { get; set; }
    public int CreatedByUserId { get; set; }
    public DateTime CreatedAt { get; set; }
}
