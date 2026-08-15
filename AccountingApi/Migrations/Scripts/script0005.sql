/* ============================================================================
   ACCOUNTING & JOB COSTING SYSTEM
   Database Schema (Microsoft SQL Server / T-SQL)

   MIGRATION: script0005.sql
   -------------------------
   Adds Equipment tracking: durable, non-consumable items (a forklift,
   scaffolding, a generator) that move between a central store and jobs, and
   come back -- unlike Items/MaterialTransactions (script0000), which model
   consumable materials that are used up and never return.

   Deliberately kept financially neutral: issuing, returning, or transferring
   equipment does NOT post a journal entry, because the equipment's value
   doesn't change when its location does (unlike a consumable, which moves
   from Asset-Inventory into Expense-WIP the moment it's issued). This is a
   pure quantity/location ledger, the same shape as MaterialTransactions but
   without the value side. If a deployment later wants acquisition cost,
   depreciation, or usage-based job costing for equipment, that's a
   deliberate, separate extension -- not assumed here.

   Two equipment-specific permissions are added: EQUIPMENT_MANAGE (create/
   edit equipment masters) and EQUIPMENT_POST (record movements). Both are
   granted to the Admin role automatically, matching every other permission.
   ============================================================================ */

USE AccountingDB;
GO

IF OBJECT_ID(N'Equipment', N'U') IS NULL
BEGIN
    CREATE TABLE Equipment (
        EquipmentId     INT IDENTITY(1,1) PRIMARY KEY,
        EquipmentCode   NVARCHAR(20)    NOT NULL,
        EquipmentName   NVARCHAR(150)   NOT NULL,
        UOM             NVARCHAR(20)    NOT NULL DEFAULT 'Unit',
        IsActive        BIT             NOT NULL DEFAULT 1,
        CreatedAt       DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT UQ_Equipment_Code UNIQUE (EquipmentCode)
    );
END
GO

/* ----------------------------------------------------------------------------
   EquipmentMovements -- one row per side of every movement (issue/return/
   transfer write two rows, same convention as MaterialTransactions). Current
   location is derived by summing QtyIn - QtyOut grouped by
   (BranchId, CostCenterId, JobId), exactly like Items' stock balance --
   a location with a positive balance and JobId NULL is "at the store"; a
   positive balance with a JobId set is "at that job."
---------------------------------------------------------------------------- */
IF OBJECT_ID(N'EquipmentMovements', N'U') IS NULL
BEGIN
    CREATE TABLE EquipmentMovements (
        EquipmentMovementId INT IDENTITY(1,1) PRIMARY KEY,
        EquipmentId         INT             NOT NULL REFERENCES Equipment(EquipmentId),
        TransactionDate     DATE            NOT NULL,
        BranchId            INT             NOT NULL REFERENCES Branches(BranchId),
        CostCenterId        INT             NULL,
        JobId               INT             NULL REFERENCES Jobs(JobId),
        MovementType        NVARCHAR(30)    NOT NULL,
        QtyIn               DECIMAL(18,4)   NOT NULL DEFAULT 0,
        QtyOut               DECIMAL(18,4)  NOT NULL DEFAULT 0,
        Notes               NVARCHAR(500)   NULL,
        CreatedByUserId     INT             NOT NULL REFERENCES Users(UserId),
        CreatedAt           DATETIME2       NOT NULL DEFAULT SYSUTCDATETIME(),
        CONSTRAINT CK_EquipMove_Type CHECK (MovementType IN ('StoreIn', 'IssueToJob', 'ReturnToStore', 'TransferBetweenJobs')),
        CONSTRAINT CK_EquipMove_OneSided CHECK (
            (QtyIn > 0 AND QtyOut = 0) OR (QtyOut > 0 AND QtyIn = 0)
        ),
        -- Same composite-FK pattern used by MaterialTransactions and Cheques:
        -- BranchId is NOT NULL here, so this alone keeps CostCenterId (when set)
        -- consistent with its branch, with no trigger needed.
        CONSTRAINT FK_EquipMove_CostCenterBranch FOREIGN KEY (CostCenterId, BranchId) REFERENCES CostCenters(CostCenterId, BranchId)
    );
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EquipMove_EquipmentId' AND object_id = OBJECT_ID(N'EquipmentMovements'))
    CREATE INDEX IX_EquipMove_EquipmentId ON EquipmentMovements(EquipmentId);
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EquipMove_JobId' AND object_id = OBJECT_ID(N'EquipmentMovements'))
    CREATE INDEX IX_EquipMove_JobId ON EquipmentMovements(JobId) WHERE JobId IS NOT NULL;
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EquipMove_BranchId' AND object_id = OBJECT_ID(N'EquipmentMovements'))
    CREATE INDEX IX_EquipMove_BranchId ON EquipmentMovements(BranchId);
GO

/* ----------------------------------------------------------------------------
   Permissions
---------------------------------------------------------------------------- */
INSERT INTO Permissions (PermissionCode, Module, Description)
SELECT v.PermissionCode, v.Module, v.Description
FROM (VALUES
    ('EQUIPMENT_MANAGE', 'Equipment', 'Create/edit equipment masters'),
    ('EQUIPMENT_POST', 'Equipment', 'Record equipment movements (store in, issue, return, transfer)')
) AS v(PermissionCode, Module, Description)
WHERE NOT EXISTS (SELECT 1 FROM Permissions p WHERE p.PermissionCode = v.PermissionCode);
GO

INSERT INTO RolePermissions (RoleId, PermissionId)
SELECT r.RoleId, p.PermissionId
FROM Roles r
CROSS JOIN Permissions p
WHERE r.RoleName = 'Admin'
  AND p.PermissionCode IN ('EQUIPMENT_MANAGE', 'EQUIPMENT_POST')
  AND NOT EXISTS (
      SELECT 1 FROM RolePermissions rp WHERE rp.RoleId = r.RoleId AND rp.PermissionId = p.PermissionId
  );
GO