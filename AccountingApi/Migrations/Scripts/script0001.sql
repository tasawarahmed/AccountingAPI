/* ============================================================================
   ACCOUNTING & JOB COSTING SYSTEM
   Database Schema (Microsoft SQL Server / T-SQL)

   MIGRATION: script0001.sql
   -------------------------
   Introduces Cost Centers as a new organizational layer:

       Company -> Branches -> Cost Centers -> Jobs

   A Cost Center belongs to exactly one Branch (e.g. "ENT Department" at
   "Indus Hospital Lahore"). A Job belongs to exactly one Cost Center, and
   therefore transitively to that Cost Center's Branch. This does not remove
   Jobs.BranchId -- it stays, denormalized but database-enforced-consistent
   via a composite foreign key against CostCenters(CostCenterId, BranchId),
   so every existing query that reads a job's branch directly keeps working
   unchanged.

   The same BranchId/JobId/PartyId tagging pattern already used on
   JournalEntryLines, MaterialTransactions, and Cheques gets a fourth,
   parallel tag: CostCenterId. It works exactly like BranchId already does --
   an optional override, NULL-able, enforced consistent with its row's
   branch by a composite FK (and, where a row can inherit its branch from a
   header rather than stating it directly, by a trigger).

   Role-based security gains a third scoping tier on UserRoles: a role
   assignment can now be company-wide (BranchId and CostCenterId both NULL),
   branch-wide (BranchId set, CostCenterId NULL), or cost-center-specific
   (both set). See Section 6 below.

   Sections:
     1. New table: CostCenters
     2. Jobs: add CostCenterId
     3. JournalEntryLines: add CostCenterId
     4. MaterialTransactions: add CostCenterId
     5. Cheques: add CostCenterId
     6. UserRoles: add CostCenterId (three-tier RBAC scoping)
     7. Indexes
     8. Seed data: COSTCENTER_MANAGE permission
   ============================================================================ */

USE AccountingDB;
GO

/* ============================================================================
   1. NEW TABLE: COST CENTERS
   ============================================================================ */

CREATE TABLE CostCenters (
    CostCenterId    INT IDENTITY(1,1) PRIMARY KEY,
    BranchId        INT             NOT NULL REFERENCES Branches(BranchId),
    CostCenterCode  NVARCHAR(20)    NOT NULL,
    CostCenterName  NVARCHAR(150)   NOT NULL,
    IsActive        BIT             NOT NULL DEFAULT 1,
    CreatedAt       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
    -- A cost center's code only needs to be unique within its own branch --
    -- "ENT" can exist at both the Lahore and Karachi branches as two
    -- distinct rows, mirroring how Branches.BranchCode is unique per Company.
    CONSTRAINT UQ_CostCenters_BranchCode UNIQUE (BranchId, CostCenterCode),
    -- Lets other tables declare a composite FK of (CostCenterId, BranchId) --
    -- trivially satisfiable since CostCenterId is already unique alone, but
    -- SQL Server requires the referenced column set to have its own unique
    -- constraint before it can be the target of a composite FK.
    CONSTRAINT UQ_CostCenters_Id_Branch UNIQUE (CostCenterId, BranchId)
);
GO

/* ============================================================================
   2. JOBS: ADD COST CENTER
   ============================================================================
   Every existing branch gets a "GENERAL" cost center so existing jobs have
   somewhere to land; rename or reorganize these via the API once real cost
   centers are set up. The column is added nullable, backfilled, then locked
   to NOT NULL -- the standard safe pattern for introducing a required
   relationship against a table that may already hold data.
   ============================================================================ */

INSERT INTO CostCenters (BranchId, CostCenterCode, CostCenterName)
SELECT BranchId, 'GENERAL', 'General / Unassigned'
FROM Branches;
GO

ALTER TABLE Jobs ADD CostCenterId INT NULL;
GO

UPDATE j
SET j.CostCenterId = cc.CostCenterId
FROM Jobs j
JOIN CostCenters cc ON cc.BranchId = j.BranchId AND cc.CostCenterCode = 'GENERAL';
GO

ALTER TABLE Jobs ALTER COLUMN CostCenterId INT NOT NULL;
GO

ALTER TABLE Jobs ADD CONSTRAINT FK_Jobs_CostCenterId FOREIGN KEY (CostCenterId) REFERENCES CostCenters(CostCenterId);
GO

-- The real integrity guarantee: whatever CostCenterId a job has, its
-- BranchId must match that cost center's own branch. This is what lets every
-- existing query/report that reads Jobs.BranchId directly keep working,
-- with the database itself refusing any insert/update that would let the
-- two drift apart.
ALTER TABLE Jobs ADD CONSTRAINT FK_Jobs_CostCenterBranch
    FOREIGN KEY (CostCenterId, BranchId) REFERENCES CostCenters(CostCenterId, BranchId);
GO

/* ============================================================================
   3. JOURNAL ENTRY LINES: ADD COST CENTER TAG
   ============================================================================
   Same override pattern as the existing BranchId column: NULL means "derive
   from context" (here, from the line's JobId if one is set), non-NULL tags
   the line directly -- e.g. a department's shared equipment cost that isn't
   tied to any one patient/job.
   ============================================================================ */

ALTER TABLE JournalEntryLines ADD CostCenterId INT NULL REFERENCES CostCenters(CostCenterId);
GO

-- Partial safety net: catches a mismatch whenever the line also states its
-- own BranchId explicitly. (Covered fully, including the case where the
-- line inherits its branch from the entry header, by the trigger below.)
ALTER TABLE JournalEntryLines ADD CONSTRAINT FK_JELines_CostCenterBranch
    FOREIGN KEY (CostCenterId, BranchId) REFERENCES CostCenters(CostCenterId, BranchId);
GO

-- Full safety net: resolves the line's *effective* branch (its own BranchId
-- override, or the entry header's) and checks the cost center belongs to
-- it. A composite FK alone can't do this because MATCH SIMPLE semantics
-- skip the check whenever BranchId is NULL (i.e. exactly the "inherit from
-- header" case this trigger exists to cover).
CREATE TRIGGER trg_JournalEntryLines_ValidateCostCenterBranch
ON JournalEntryLines
AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN JournalEntries je ON je.JournalEntryId = i.JournalEntryId
        JOIN CostCenters cc ON cc.CostCenterId = i.CostCenterId
        WHERE i.CostCenterId IS NOT NULL
          AND cc.BranchId <> COALESCE(i.BranchId, je.BranchId)
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51002, 'A journal line''s cost center must belong to its effective branch (its own branch override, or the entry header''s branch).', 1;
    END
END;
GO

/* ============================================================================
   4. MATERIAL TRANSACTIONS: ADD COST CENTER TAG
   ============================================================================
   BranchId is NOT NULL on this table already (unlike JournalEntryLines), so
   a composite FK alone gives full protection here -- no trigger needed.
   ============================================================================ */

ALTER TABLE MaterialTransactions ADD CostCenterId INT NULL REFERENCES CostCenters(CostCenterId);
GO

ALTER TABLE MaterialTransactions ADD CONSTRAINT FK_MaterialTxn_CostCenterBranch
    FOREIGN KEY (CostCenterId, BranchId) REFERENCES CostCenters(CostCenterId, BranchId);
GO

/* ============================================================================
   5. CHEQUES: ADD COST CENTER TAG
   ============================================================================
   Same reasoning as MaterialTransactions -- BranchId is already NOT NULL here.
   ============================================================================ */

ALTER TABLE Cheques ADD CostCenterId INT NULL REFERENCES CostCenters(CostCenterId);
GO

ALTER TABLE Cheques ADD CONSTRAINT FK_Cheques_CostCenterBranch
    FOREIGN KEY (CostCenterId, BranchId) REFERENCES CostCenters(CostCenterId, BranchId);
GO

/* ============================================================================
   6. USER ROLES: THREE-TIER SCOPING (Company / Branch / Cost Center)
   ============================================================================
   A role assignment now scopes to exactly one of three levels:
     - BranchId NULL,     CostCenterId NULL     -> company-wide
     - BranchId set,      CostCenterId NULL     -> every cost center in that branch
     - BranchId set,      CostCenterId set       -> that cost center only

   CostCenterId can never be set without BranchId (a cost-center scope with
   no stated branch is ambiguous) -- enforced below by a CHECK constraint,
   which in turn guarantees the composite FK always actually fires whenever
   CostCenterId is used here (unlike JournalEntryLines, there's no
   "inherited branch" case to worry about, so no trigger is needed).
   ============================================================================ */

ALTER TABLE UserRoles ADD CostCenterId INT NULL REFERENCES CostCenters(CostCenterId);
GO

ALTER TABLE UserRoles ADD CONSTRAINT CK_UserRoles_CostCenterNeedsBranch
    CHECK (CostCenterId IS NULL OR BranchId IS NOT NULL);
GO

ALTER TABLE UserRoles ADD CONSTRAINT FK_UserRoles_CostCenterBranch
    FOREIGN KEY (CostCenterId, BranchId) REFERENCES CostCenters(CostCenterId, BranchId);
GO

-- Replace the old two-tier uniqueness rule with a three-tier one.
DROP INDEX UQ_UserRoles_WithBranch ON UserRoles;
GO
DROP INDEX UQ_UserRoles_NoBranch ON UserRoles;
GO

CREATE UNIQUE INDEX UQ_UserRoles_CompanyWide
    ON UserRoles(UserId, RoleId)
    WHERE BranchId IS NULL AND CostCenterId IS NULL;
GO

CREATE UNIQUE INDEX UQ_UserRoles_BranchWide
    ON UserRoles(UserId, RoleId, BranchId)
    WHERE BranchId IS NOT NULL AND CostCenterId IS NULL;
GO

CREATE UNIQUE INDEX UQ_UserRoles_CostCenterScoped
    ON UserRoles(UserId, RoleId, BranchId, CostCenterId)
    WHERE CostCenterId IS NOT NULL;
GO

/* ============================================================================
   7. INDEXES
   ============================================================================ */

CREATE INDEX IX_CostCenters_BranchId    ON CostCenters(BranchId);
CREATE INDEX IX_Jobs_CostCenterId       ON Jobs(CostCenterId);
CREATE INDEX IX_JELines_CostCenterId    ON JournalEntryLines(CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_MaterialTxn_CostCenterId ON MaterialTransactions(CostCenterId) WHERE CostCenterId IS NOT NULL;
CREATE INDEX IX_Cheques_CostCenterId    ON Cheques(CostCenterId) WHERE CostCenterId IS NOT NULL;
GO

/* ============================================================================
   8. SEED DATA: NEW PERMISSION
   ============================================================================ */

INSERT INTO Permissions (PermissionCode, Module, Description) VALUES
    ('COSTCENTER_MANAGE', 'Admin', 'Create/edit cost centers');
GO

INSERT INTO RolePermissions (RoleId, PermissionId)
SELECT (SELECT RoleId FROM Roles WHERE RoleName = 'Admin'), PermissionId
FROM Permissions
WHERE PermissionCode = 'COSTCENTER_MANAGE';
GO
