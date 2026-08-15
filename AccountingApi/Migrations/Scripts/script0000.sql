/* ============================================================================
   ACCOUNTING & JOB COSTING SYSTEM
   Database Schema (Microsoft SQL Server / T-SQL)

   MIGRATION: script0000.sql  (baseline)
   -------------------------------------
   This is migration #0 -- the baseline schema. All future schema changes are
   added as script0001.sql, script0002.sql, ... in this same folder, each one
   a forward-only, idempotent-safe change. Never edit an already-shipped
   script; add a new one. The API's MigrationRunner tracks which scripts have
   been applied in the SchemaMigrations table (created at the end of this
   script) and applies any that are missing, in numeric order, on startup.

   Sections:
     1. Organization
     2. Authentication & Authorization (RBAC)
     3. Parties (Customers / Vendors)
     4. Chart of Accounts
     5. Fiscal Periods
     6. Jobs / Site Costing
     7. Transactions (Double-Entry Journal)
     8. Materials & Quantity Ledger
     9. Payments (Cheques)
    10. Indexes
    11. Triggers
    12. Seed / Reference Data
    13. Migration Tracking
   ============================================================================ */

--CREATE DATABASE AccountingDB;
--GO
USE AccountingDB;
GO

/* ============================================================================
   1. ORGANIZATION
   ============================================================================ */

IF OBJECT_ID(N'Company', N'U') IS NULL
BEGIN
    CREATE TABLE Company (
        CompanyId               INT IDENTITY(1,1) PRIMARY KEY,
        CompanyName             NVARCHAR(200)   NOT NULL,
        RegistrationNo          NVARCHAR(50)    NULL,
        TaxId                   NVARCHAR(50)    NULL,
        Address                 NVARCHAR(300)   NULL,
        BaseCurrency            CHAR(3)         NOT NULL DEFAULT 'PKR',
        FiscalYearStartMonth    TINYINT         NOT NULL DEFAULT 7,
        CreatedAt               DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_Company_FYStartMonth CHECK (FiscalYearStartMonth BETWEEN 1 AND 12)
    );
END
GO

IF OBJECT_ID(N'Branches', N'U') IS NULL
BEGIN
    CREATE TABLE Branches (
        BranchId        INT IDENTITY(1,1) PRIMARY KEY,
        CompanyId       INT             NOT NULL REFERENCES Company(CompanyId),
        BranchCode      NVARCHAR(20)    NOT NULL,
        BranchName      NVARCHAR(150)   NOT NULL,
        Address         NVARCHAR(300)   NULL,
        Email           NVARCHAR(150)   NULL,
        ContactPerson   NVARCHAR(150)   NULL,
        ContactNumber   NVARCHAR(30)    NULL,
        IsHeadOffice    BIT             NOT NULL DEFAULT 0,
        IsActive        BIT             NOT NULL DEFAULT 1,
        CreatedAt       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_Branches_Code UNIQUE (CompanyId, BranchCode)
    );
END
GO

/* ============================================================================
   2. AUTHENTICATION & AUTHORIZATION (Full RBAC)
   ============================================================================ */

IF OBJECT_ID(N'Users', N'U') IS NULL
BEGIN
    CREATE TABLE Users (
        UserId          INT IDENTITY(1,1) PRIMARY KEY,
        Username        NVARCHAR(50)    NOT NULL UNIQUE,
        Email           NVARCHAR(150)   NOT NULL UNIQUE,
        PasswordHash    VARBINARY(256)  NOT NULL,
        PasswordSalt    VARBINARY(128)  NOT NULL,
        FullName        NVARCHAR(150)   NOT NULL,
        DefaultBranchId INT             NULL REFERENCES Branches(BranchId),
        IsActive        BIT             NOT NULL DEFAULT 1,
        LastLoginAt     DATETIME2       NULL,
        CreatedAt       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        UpdatedAt       DATETIME2       NULL
    );
END
GO

IF OBJECT_ID(N'Roles', N'U') IS NULL
BEGIN
    CREATE TABLE Roles (
        RoleId          INT IDENTITY(1,1) PRIMARY KEY,
        RoleName        NVARCHAR(100)   NOT NULL UNIQUE,
        Description     NVARCHAR(300)   NULL,
        IsSystemRole    BIT             NOT NULL DEFAULT 0
    );
END
GO

IF OBJECT_ID(N'Permissions', N'U') IS NULL
BEGIN
    CREATE TABLE Permissions (
        PermissionId    INT IDENTITY(1,1) PRIMARY KEY,
        PermissionCode  NVARCHAR(100)   NOT NULL UNIQUE,
        Module          NVARCHAR(50)    NOT NULL,
        Description     NVARCHAR(300)   NULL
    );
END
GO

IF OBJECT_ID(N'RolePermissions', N'U') IS NULL
BEGIN
    CREATE TABLE RolePermissions (
        RoleId          INT NOT NULL REFERENCES Roles(RoleId) ON DELETE CASCADE,
        PermissionId    INT NOT NULL REFERENCES Permissions(PermissionId) ON DELETE CASCADE,
        CONSTRAINT PK_RolePermissions PRIMARY KEY (RoleId, PermissionId)
    );
END
GO

-- UserRoles: BranchId is nullable ("this role applies company-wide"), so it
-- cannot be part of a PRIMARY KEY (SQL Server disallows nullable PK columns).
-- A surrogate key + two filtered unique indexes enforce the real business rule:
--   at most one company-wide assignment, and at most one per-branch assignment,
--   for a given (User, Role).
IF OBJECT_ID(N'UserRoles', N'U') IS NULL
BEGIN
    CREATE TABLE UserRoles (
        UserRoleId  INT IDENTITY(1,1) PRIMARY KEY,
        UserId      INT NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
        RoleId      INT NOT NULL REFERENCES Roles(RoleId),
        BranchId    INT NULL REFERENCES Branches(BranchId),
        CreatedAt   DATETIME2 NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_UserRoles_WithBranch' AND object_id = OBJECT_ID(N'UserRoles'))
    CREATE UNIQUE INDEX UQ_UserRoles_WithBranch
        ON UserRoles(UserId, RoleId, BranchId)
        WHERE BranchId IS NOT NULL;
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'UQ_UserRoles_NoBranch' AND object_id = OBJECT_ID(N'UserRoles'))
    CREATE UNIQUE INDEX UQ_UserRoles_NoBranch
        ON UserRoles(UserId, RoleId)
        WHERE BranchId IS NULL;
GO

IF OBJECT_ID(N'RefreshTokens', N'U') IS NULL
BEGIN
    CREATE TABLE RefreshTokens (
        TokenId         INT IDENTITY(1,1) PRIMARY KEY,
        UserId          INT             NOT NULL REFERENCES Users(UserId) ON DELETE CASCADE,
        TokenHash       VARBINARY(256)  NOT NULL,
        ExpiresAt       DATETIME2       NOT NULL,
        RevokedAt       DATETIME2       NULL,
        CreatedByIp     VARCHAR(45)     NULL,
        CreatedAt       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
GO

IF OBJECT_ID(N'AuditLogs', N'U') IS NULL
BEGIN
    CREATE TABLE AuditLogs (
        AuditLogId      BIGINT IDENTITY(1,1) PRIMARY KEY,
        UserId          INT             NOT NULL REFERENCES Users(UserId),
        Action          NVARCHAR(50)    NOT NULL,
        EntityName      NVARCHAR(100)   NOT NULL,
        EntityId        INT             NOT NULL,
        OldValue        NVARCHAR(MAX)   NULL,
        NewValue        NVARCHAR(MAX)   NULL,
        IPAddress       VARCHAR(45)     NULL,
        Timestamp       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
GO

/* ============================================================================
   3. PARTIES (Customers / Vendors / Employees)
   ============================================================================ */

IF OBJECT_ID(N'Parties', N'U') IS NULL
BEGIN
    CREATE TABLE Parties (
        PartyId         INT IDENTITY(1,1) PRIMARY KEY,
        PartyName       NVARCHAR(150)   NOT NULL,
        PartyType       NVARCHAR(20)    NOT NULL,
        Address         NVARCHAR(300)   NULL,
        Email           NVARCHAR(150)   NULL,
        ContactNumber   NVARCHAR(30)    NULL,
        IsActive        BIT             NOT NULL DEFAULT 1,
        CreatedAt       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_Parties_Type CHECK (PartyType IN ('Customer','Vendor','Employee','Other'))
    );
END
GO

/* ============================================================================
   4. CHART OF ACCOUNTS
   ============================================================================ */

IF OBJECT_ID(N'AccountTypes', N'U') IS NULL
BEGIN
    CREATE TABLE AccountTypes (
        AccountTypeId   INT IDENTITY(1,1) PRIMARY KEY,
        TypeName        NVARCHAR(50)    NOT NULL UNIQUE,
        NormalBalance   NVARCHAR(6)     NOT NULL,
        ReportCategory  NVARCHAR(30)    NOT NULL,
        CONSTRAINT CK_AccountTypes_Balance CHECK (NormalBalance IN ('Debit','Credit')),
        CONSTRAINT CK_AccountTypes_Report CHECK (ReportCategory IN ('BalanceSheet','IncomeStatement'))
    );
END
GO

IF OBJECT_ID(N'ChartOfAccounts', N'U') IS NULL
BEGIN
    CREATE TABLE ChartOfAccounts (
        AccountId           INT IDENTITY(1,1) PRIMARY KEY,
        AccountCode         NVARCHAR(20)    NOT NULL UNIQUE,
        AccountName         NVARCHAR(150)   NOT NULL,
        AccountTypeId       INT             NOT NULL REFERENCES AccountTypes(AccountTypeId),
        ParentAccountId     INT             NULL REFERENCES ChartOfAccounts(AccountId),
        IsControlAccount    BIT             NOT NULL DEFAULT 0,
        AllowDirectPosting  BIT             NOT NULL DEFAULT 1,
        IsActive            BIT             NOT NULL DEFAULT 1,
        CreatedAt           DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME()
    );
END
GO

/* ============================================================================
   5. FISCAL PERIODS
   ============================================================================ */

IF OBJECT_ID(N'FiscalYears', N'U') IS NULL
BEGIN
    CREATE TABLE FiscalYears (
        FiscalYearId    INT IDENTITY(1,1) PRIMARY KEY,
        CompanyId       INT     NOT NULL REFERENCES Company(CompanyId),
        YearName        NVARCHAR(20) NOT NULL,
        StartDate       DATE    NOT NULL,
        EndDate         DATE    NOT NULL,
        IsClosed        BIT     NOT NULL DEFAULT 0,
        CONSTRAINT UQ_FiscalYears_Name UNIQUE (CompanyId, YearName),
        CONSTRAINT CK_FiscalYears_Dates CHECK (EndDate > StartDate)
    );
END
GO

IF OBJECT_ID(N'AccountingPeriods', N'U') IS NULL
BEGIN
    CREATE TABLE AccountingPeriods (
        PeriodId        INT IDENTITY(1,1) PRIMARY KEY,
        FiscalYearId    INT     NOT NULL REFERENCES FiscalYears(FiscalYearId),
        PeriodName      NVARCHAR(20) NOT NULL,
        StartDate       DATE    NOT NULL,
        EndDate         DATE    NOT NULL,
        IsClosed        BIT     NOT NULL DEFAULT 0,
        ClosedBy        INT     NULL REFERENCES Users(UserId),
        ClosedAt        DATETIME2 NULL,
        CONSTRAINT UQ_Periods_Name UNIQUE (FiscalYearId, PeriodName),
        CONSTRAINT CK_Periods_Dates CHECK (EndDate > StartDate)
    );
END
GO

/* ============================================================================
   6. TRANSACTIONS -- header + Jobs sit together because Jobs.ClosingEntryId
      references JournalEntries, and JournalEntryLines references Jobs.
      Creation order below avoids any circular dependency.
   ============================================================================ */

IF OBJECT_ID(N'TransactionTypes', N'U') IS NULL
BEGIN
    CREATE TABLE TransactionTypes (
        TransactionTypeId  INT IDENTITY(1,1) PRIMARY KEY,
        TypeName           NVARCHAR(50) NOT NULL UNIQUE
    );
END
GO

IF OBJECT_ID(N'JournalEntries', N'U') IS NULL
BEGIN
    CREATE TABLE JournalEntries (
        JournalEntryId      INT IDENTITY(1,1) PRIMARY KEY,
        EntryNo             NVARCHAR(30)    NOT NULL UNIQUE,
        BranchId            INT             NOT NULL REFERENCES Branches(BranchId),
        PeriodId            INT             NOT NULL REFERENCES AccountingPeriods(PeriodId),
        TransactionTypeId   INT             NOT NULL REFERENCES TransactionTypes(TransactionTypeId),
        EntryDate           DATE            NOT NULL,
        ReferenceNo         NVARCHAR(50)    NULL,
        Narration           NVARCHAR(500)   NULL,
        Status              NVARCHAR(20)    NOT NULL DEFAULT 'Draft',
        CreatedBy           INT             NOT NULL REFERENCES Users(UserId),
        CreatedAt           DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        PostedBy            INT             NULL REFERENCES Users(UserId),
        PostedAt            DATETIME2       NULL,
        ReversedEntryId     INT             NULL REFERENCES JournalEntries(JournalEntryId),
        CONSTRAINT CK_JournalEntries_Status CHECK (Status IN ('Draft','Posted','Reversed','Void'))
    );
END
GO

/* ============================================================================
   7. JOBS / SITE COSTING  (a "job" and a "site" are the same entity)
   ============================================================================ */

IF OBJECT_ID(N'Jobs', N'U') IS NULL
BEGIN
    CREATE TABLE Jobs (
        JobId               INT IDENTITY(1,1) PRIMARY KEY,
        JobCode             NVARCHAR(20)    NOT NULL UNIQUE,
        JobName             NVARCHAR(200)   NOT NULL,
        BranchId            INT             NOT NULL REFERENCES Branches(BranchId),
        ClientId            INT             NOT NULL REFERENCES Parties(PartyId),
        ContractAmount      DECIMAL(18,2)   NOT NULL,
        ContractStartDate   DATE            NOT NULL,
        ContractEndDate     DATE            NULL,
        Status              NVARCHAR(20)    NOT NULL DEFAULT 'Open',
        ClosedDate          DATE            NULL,
        ClosingEntryId      INT             NULL REFERENCES JournalEntries(JournalEntryId),
        CreatedAt           DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_Jobs_ContractAmount CHECK (ContractAmount >= 0),
        CONSTRAINT CK_Jobs_Status CHECK (Status IN ('Open','Closed','Cancelled')),
        CONSTRAINT CK_Jobs_ContractDates CHECK (ContractEndDate IS NULL OR ContractEndDate > ContractStartDate)
    );
END
GO

IF OBJECT_ID(N'JournalEntryLines', N'U') IS NULL
BEGIN
    CREATE TABLE JournalEntryLines (
        JournalEntryLineId  INT IDENTITY(1,1) PRIMARY KEY,
        JournalEntryId      INT             NOT NULL,
        LineNos              SMALLINT        NOT NULL,
        AccountId           INT             NOT NULL REFERENCES ChartOfAccounts(AccountId),
        BranchId            INT             NULL REFERENCES Branches(BranchId),   -- override; NULL = use header's branch
        JobId               INT             NULL REFERENCES Jobs(JobId),
        PartyId             INT             NULL REFERENCES Parties(PartyId),
        DebitAmount         DECIMAL(18,2)   NOT NULL DEFAULT 0,
        CreditAmount        DECIMAL(18,2)   NOT NULL DEFAULT 0,
        Description          NVARCHAR(500)  NULL,
        CONSTRAINT UQ_JELines_EntryLine UNIQUE (JournalEntryId, LineNos),
        CONSTRAINT CK_JELines_NonNegative CHECK (DebitAmount >= 0 AND CreditAmount >= 0),
        CONSTRAINT CK_JELines_OneSided CHECK (
            (DebitAmount > 0 AND CreditAmount = 0) OR (CreditAmount > 0 AND DebitAmount = 0)
        ),
        CONSTRAINT FK_JELines_JournalEntry FOREIGN KEY (JournalEntryId) REFERENCES JournalEntries(JournalEntryId) ON DELETE CASCADE
    );
END
GO

/* ============================================================================
   8. MATERIALS & QUANTITY LEDGER
   ============================================================================ */

IF OBJECT_ID(N'UnitsOfMeasure', N'U') IS NULL
BEGIN
    CREATE TABLE UnitsOfMeasure (
        UOMId       INT IDENTITY(1,1) PRIMARY KEY,
        UOMCode     NVARCHAR(10)    NOT NULL UNIQUE,
        UOMName     NVARCHAR(50)    NOT NULL
    );
END
GO

IF OBJECT_ID(N'Items', N'U') IS NULL
BEGIN
    CREATE TABLE Items (
        ItemId              INT IDENTITY(1,1) PRIMARY KEY,
        ItemCode            NVARCHAR(20)    NOT NULL UNIQUE,
        ItemName            NVARCHAR(150)   NOT NULL,
        DeliveryUOMId       INT             NOT NULL REFERENCES UnitsOfMeasure(UOMId),
        ConsumptionUOMId    INT             NOT NULL REFERENCES UnitsOfMeasure(UOMId),
        ConversionFactor    DECIMAL(18,6)   NOT NULL DEFAULT 1,
        IsActive            BIT             NOT NULL DEFAULT 1,
        CONSTRAINT CK_Items_Conversion CHECK (ConversionFactor > 0)
    );
END
GO

-- One row per line where an item physically moves. Populated by the same
-- stored procedure that writes the matching JournalEntryLines rows, in the
-- same transaction -- never by a trigger (see documentation, section 6).
IF OBJECT_ID(N'MaterialTransactions', N'U') IS NULL
BEGIN
    CREATE TABLE MaterialTransactions (
        MaterialTransactionId  INT IDENTITY(1,1) PRIMARY KEY,
        JournalEntryLineId     INT             NOT NULL REFERENCES JournalEntryLines(JournalEntryLineId),
        TransactionDate        DATE            NOT NULL,
        ItemId                 INT             NOT NULL REFERENCES Items(ItemId),
        BranchId               INT             NOT NULL REFERENCES Branches(BranchId),
        JobId                  INT             NULL REFERENCES Jobs(JobId),
        TransactionType        NVARCHAR(30)    NOT NULL,
        QtyIn                  DECIMAL(18,4)   NOT NULL DEFAULT 0,
        QtyOut                 DECIMAL(18,4)   NOT NULL DEFAULT 0,
        UnitCost               DECIMAL(18,4)   NOT NULL,
        CONSTRAINT CK_MaterialTxn_Type CHECK (TransactionType IN
            ('Purchase','DirectPurchase','IssueToJob','ReturnFromJob','TransferBetweenJobs')),
        CONSTRAINT CK_MaterialTxn_NonNegative CHECK (QtyIn >= 0 AND QtyOut >= 0 AND UnitCost >= 0),
        CONSTRAINT CK_MaterialTxn_OneSided CHECK (
            (QtyIn > 0 AND QtyOut = 0) OR (QtyOut > 0 AND QtyIn = 0)
        )
    );
END
GO

/* ============================================================================
   9. PAYMENTS -- CHEQUE TRACKING
   ============================================================================ */

IF OBJECT_ID(N'Cheques', N'U') IS NULL
BEGIN
    CREATE TABLE Cheques (
        ChequeId                INT IDENTITY(1,1) PRIMARY KEY,
        ChequeNo                NVARCHAR(30)    NOT NULL,
        ChequeDate              DATE            NOT NULL,
        Direction               NVARCHAR(10)    NOT NULL,
        Amount                  DECIMAL(18,2)   NOT NULL,
        DrawnOnBank             NVARCHAR(100)   NULL,
        PartyId                 INT             NOT NULL REFERENCES Parties(PartyId),
        JobId                   INT             NULL REFERENCES Jobs(JobId),
        BranchId                INT             NOT NULL REFERENCES Branches(BranchId),
        BankAccountId           INT             NOT NULL REFERENCES ChartOfAccounts(AccountId),
        Status                  NVARCHAR(20)    NOT NULL DEFAULT 'Pending',
        IssueOrReceiveDate      DATE            NOT NULL,
        ClearedDate             DATE            NULL,
        BouncedDate             DATE            NULL,
        InitialJournalEntryId   INT             NOT NULL REFERENCES JournalEntries(JournalEntryId),
        ClearingJournalEntryId  INT             NULL REFERENCES JournalEntries(JournalEntryId),
        CreatedAt               DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_Cheques_Direction CHECK (Direction IN ('Received','Issued')),
        CONSTRAINT CK_Cheques_Amount CHECK (Amount > 0),
        CONSTRAINT CK_Cheques_Status CHECK (Status IN ('Pending','Deposited','Cleared','Bounced','Cancelled'))
    );
END
GO

/* ============================================================================
   10. INDEXES
   ============================================================================ */

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_DefaultBranch' AND object_id = OBJECT_ID(N'Users'))
    CREATE INDEX IX_Users_DefaultBranch ON Users(DefaultBranchId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ChartOfAccounts_ParentId' AND object_id = OBJECT_ID(N'ChartOfAccounts'))
    CREATE INDEX IX_ChartOfAccounts_ParentId ON ChartOfAccounts(ParentAccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_ChartOfAccounts_TypeId' AND object_id = OBJECT_ID(N'ChartOfAccounts'))
    CREATE INDEX IX_ChartOfAccounts_TypeId ON ChartOfAccounts(AccountTypeId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JournalEntries_BranchPeriod' AND object_id = OBJECT_ID(N'JournalEntries'))
    CREATE INDEX IX_JournalEntries_BranchPeriod ON JournalEntries(BranchId, PeriodId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JournalEntries_Status' AND object_id = OBJECT_ID(N'JournalEntries'))
    CREATE INDEX IX_JournalEntries_Status ON JournalEntries(Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JELines_AccountId' AND object_id = OBJECT_ID(N'JournalEntryLines'))
    CREATE INDEX IX_JELines_AccountId ON JournalEntryLines(AccountId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JELines_JobId' AND object_id = OBJECT_ID(N'JournalEntryLines'))
    CREATE INDEX IX_JELines_JobId ON JournalEntryLines(JobId) WHERE JobId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JELines_PartyId' AND object_id = OBJECT_ID(N'JournalEntryLines'))
    CREATE INDEX IX_JELines_PartyId ON JournalEntryLines(PartyId) WHERE PartyId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JELines_BranchId' AND object_id = OBJECT_ID(N'JournalEntryLines'))
    CREATE INDEX IX_JELines_BranchId ON JournalEntryLines(BranchId) WHERE BranchId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_BranchId' AND object_id = OBJECT_ID(N'Jobs'))
    CREATE INDEX IX_Jobs_BranchId ON Jobs(BranchId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_ClientId' AND object_id = OBJECT_ID(N'Jobs'))
    CREATE INDEX IX_Jobs_ClientId ON Jobs(ClientId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Jobs_Status' AND object_id = OBJECT_ID(N'Jobs'))
    CREATE INDEX IX_Jobs_Status ON Jobs(Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MaterialTxn_ItemBranchJob' AND object_id = OBJECT_ID(N'MaterialTransactions'))
    CREATE INDEX IX_MaterialTxn_ItemBranchJob ON MaterialTransactions(ItemId, BranchId, JobId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_MaterialTxn_LineId' AND object_id = OBJECT_ID(N'MaterialTransactions'))
    CREATE INDEX IX_MaterialTxn_LineId ON MaterialTransactions(JournalEntryLineId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Cheques_PartyId' AND object_id = OBJECT_ID(N'Cheques'))
    CREATE INDEX IX_Cheques_PartyId ON Cheques(PartyId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Cheques_JobId' AND object_id = OBJECT_ID(N'Cheques'))
    CREATE INDEX IX_Cheques_JobId ON Cheques(JobId) WHERE JobId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Cheques_Status' AND object_id = OBJECT_ID(N'Cheques'))
    CREATE INDEX IX_Cheques_Status ON Cheques(Status);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLogs_Entity' AND object_id = OBJECT_ID(N'AuditLogs'))
    CREATE INDEX IX_AuditLogs_Entity ON AuditLogs(EntityName, EntityId);
GO

/* ============================================================================
   11. TRIGGERS
   ============================================================================
   CREATE OR ALTER is used instead of a plain CREATE for both triggers below --
   it (re)defines the trigger whether or not it already exists, so this
   section is naturally safe to re-run without any separate existence check.
   ============================================================================ */

-- A) A journal entry can only move INTO 'Posted' status if its lines balance.
--    This intentionally does NOT fire on every line insert -- a Draft entry
--    is naturally unbalanced while its lines are still being entered one by
--    one. It only checks at the moment Status is changed to 'Posted'.
GO
CREATE OR ALTER TRIGGER trg_JournalEntries_ValidatePosting
ON JournalEntries
AFTER UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    IF NOT UPDATE(Status)
        RETURN;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN deleted d ON d.JournalEntryId = i.JournalEntryId
        WHERE i.Status = 'Posted' AND d.Status <> 'Posted'
    )
    BEGIN
        IF EXISTS (
            SELECT jel.JournalEntryId
            FROM JournalEntryLines jel
            JOIN inserted i ON i.JournalEntryId = jel.JournalEntryId
            JOIN deleted d ON d.JournalEntryId = jel.JournalEntryId
            WHERE i.Status = 'Posted' AND d.Status <> 'Posted'
            GROUP BY jel.JournalEntryId
            HAVING SUM(jel.DebitAmount) <> SUM(jel.CreditAmount)
        )
        BEGIN
            ROLLBACK TRANSACTION;
            THROW 51000, 'Cannot post an unbalanced journal entry: debits must equal credits.', 1;
        END
    END
END;
GO

-- B) Safety net: a material transaction's value must reconcile with the
--    Debit/Credit of the journal line it's linked to. This does not create
--    the records -- it only catches a bug in the posting procedure.
CREATE OR ALTER TRIGGER trg_MaterialTransactions_ValidateValue
ON MaterialTransactions
AFTER INSERT
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (
        SELECT 1
        FROM inserted mt
        JOIN JournalEntryLines jel ON jel.JournalEntryLineId = mt.JournalEntryLineId
        WHERE ABS(
                  (mt.QtyIn - mt.QtyOut) * mt.UnitCost
                  - (jel.DebitAmount - jel.CreditAmount)
              ) > 0.01
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51001, 'Material transaction value does not reconcile with its journal entry line.', 1;
    END
END;
GO

/* ============================================================================
   12. SEED / REFERENCE DATA
   ============================================================================ */

INSERT INTO AccountTypes (TypeName, NormalBalance, ReportCategory)
SELECT v.TypeName, v.NormalBalance, v.ReportCategory
FROM (VALUES
    ('Asset',     'Debit',  'BalanceSheet'),
    ('Liability', 'Credit', 'BalanceSheet'),
    ('Equity',    'Credit', 'BalanceSheet'),
    ('Revenue',   'Credit', 'IncomeStatement'),
    ('Expense',   'Debit',  'IncomeStatement')
) AS v(TypeName, NormalBalance, ReportCategory)
WHERE NOT EXISTS (SELECT 1 FROM AccountTypes a WHERE a.TypeName = v.TypeName);
GO

INSERT INTO ChartOfAccounts (AccountCode, AccountName, AccountTypeId, AllowDirectPosting)
SELECT v.AccountCode, v.AccountName, v.AccountTypeId, v.AllowDirectPosting
FROM (VALUES
    ('1000', 'Cash',                          1, 1),
    ('1010', 'Bank',                          1, 1),
    ('1100', 'Cheques in Hand',               1, 1),
    ('1200', 'Accounts Receivable',           1, 1),
    ('1300', 'Inventory',                     1, 1),
    ('1500', 'Work in Progress - Jobs',       1, 1),
    ('2000', 'Accounts Payable',              2, 1),
    ('2100', 'Advance from Customer',         2, 1),
    ('2200', 'Cheques Payable (Outstanding)', 2, 1),
    ('3000', 'Share Capital',                 3, 1),
    ('4100', 'Job Revenue',                   4, 1),
    ('5100', 'Cost of Jobs Completed',        5, 1)
) AS v(AccountCode, AccountName, AccountTypeId, AllowDirectPosting)
WHERE NOT EXISTS (SELECT 1 FROM ChartOfAccounts c WHERE c.AccountCode = v.AccountCode);
GO

INSERT INTO TransactionTypes (TypeName)
SELECT v.TypeName
FROM (VALUES
    ('Journal Voucher'), ('Payment'), ('Receipt'), ('Sales Invoice'),
    ('Purchase Invoice'), ('Contra'), ('Stock Transfer'), ('Job Closing')
) AS v(TypeName)
WHERE NOT EXISTS (SELECT 1 FROM TransactionTypes t WHERE t.TypeName = v.TypeName);
GO

INSERT INTO UnitsOfMeasure (UOMCode, UOMName)
SELECT v.UOMCode, v.UOMName
FROM (VALUES
    ('NOS', 'Number'), ('BAG', 'Bag'), ('KG', 'Kilogram'),
    ('CFT', 'Cubic Feet'), ('LTR', 'Litre'), ('TON', 'Ton')
) AS v(UOMCode, UOMName)
WHERE NOT EXISTS (SELECT 1 FROM UnitsOfMeasure u WHERE u.UOMCode = v.UOMCode);
GO

INSERT INTO Permissions (PermissionCode, Module, Description)
SELECT v.PermissionCode, v.Module, v.Description
FROM (VALUES
    ('JOURNAL_CREATE',  'Accounting', 'Create draft journal entries'),
    ('JOURNAL_POST',    'Accounting', 'Post journal entries to the ledger'),
    ('JOURNAL_REVERSE', 'Accounting', 'Reverse posted journal entries'),
    ('COA_MANAGE',      'Accounting', 'Create/edit chart of accounts'),
    ('PERIOD_MANAGE',   'Accounting', 'Create fiscal years and accounting periods'),
    ('PERIOD_CLOSE',    'Accounting', 'Close accounting periods'),
    ('REPORT_VIEW',     'Reporting',  'View ledger/trial balance/P&L/balance sheet'),
    ('JOB_MANAGE',      'Jobs',       'Create/edit jobs and sites'),
    ('JOB_CLOSE',       'Jobs',       'Close a job and recognize profit/loss'),
    ('MATERIAL_MANAGE', 'Materials',  'Create items and units of measure'),
    ('MATERIAL_POST',   'Materials',  'Record purchases, issues, returns, and transfers'),
    ('CHEQUE_MANAGE',   'Payments',   'Record, clear, and bounce cheques'),
    ('BRANCH_MANAGE',   'Admin',      'Create/edit branches'),
    ('PARTY_MANAGE',    'Admin',      'Create/edit customers and vendors'),
    ('USER_MANAGE',     'Admin',      'Create/edit users'),
    ('ROLE_MANAGE',     'Admin',      'Create/edit roles and permissions')
) AS v(PermissionCode, Module, Description)
WHERE NOT EXISTS (SELECT 1 FROM Permissions p WHERE p.PermissionCode = v.PermissionCode);
GO

INSERT INTO Roles (RoleName, Description, IsSystemRole)
SELECT v.RoleName, v.Description, v.IsSystemRole
FROM (VALUES
    ('Admin',      'Full system access',                         1),
    ('Accountant', 'Creates, posts, and reports on transactions', 0),
    ('DataEntry',  'Creates draft transactions only',             0),
    ('Auditor',    'Read-only access to all reports',             0)
) AS v(RoleName, Description, IsSystemRole)
WHERE NOT EXISTS (SELECT 1 FROM Roles r WHERE r.RoleName = v.RoleName);
GO

INSERT INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r
CROSS JOIN Permissions p
WHERE r.RoleName = 'Admin'
  AND NOT EXISTS (
      SELECT 1 FROM RolePermissions rp WHERE rp.RoleId = r.RoleId AND rp.PermissionId = p.PermissionId
  );
GO

/* ============================================================================
   13. MIGRATION TRACKING
   ============================================================================
   Written to by the API's MigrationRunner, not by hand. Every script file
   (this one included) gets exactly one row here once it has been fully
   applied. On startup the API reads this table to decide which of the
   numbered scripts in Migrations/Scripts still need to run.
   ============================================================================ */

IF NOT EXISTS (
    SELECT 1
    FROM sys.tables
    WHERE name = 'SchemaMigrations'
      AND schema_id = SCHEMA_ID('dbo')
)
BEGIN
    CREATE TABLE dbo.SchemaMigrations (
        ScriptName  NVARCHAR(50)    NOT NULL PRIMARY KEY,
        AppliedAt   DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        Checksum    VARBINARY(32)   NULL,
        AppliedBy   NVARCHAR(128)   NULL
    );
END
GO
