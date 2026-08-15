/* ============================================================================
   ACCOUNTING & JOB COSTING SYSTEM
   Database Schema (Microsoft SQL Server / T-SQL)

   MIGRATION: script0002.sql
   -------------------------
   Adds the mechanism for recording transfers between organizational units --
   Head Office to/from a Branch, a Cost Center, or a Job directly (and the
   reverse direction), at any level, skipping intermediate levels if needed.

   No new tagging columns are needed for this: JournalEntryLines already lets
   each line carry its own BranchId/CostCenterId/JobId, independent of the
   entry header, which is exactly what's needed to have one line "belong" to
   Head Office and another line in the *same* entry belong to a different
   Branch, Cost Center, or Job.

   What was missing was somewhere for the value to land on each side so that
   each unit's own subset of lines stays balanced on its own -- otherwise a
   Branch-level (or Cost-Center-level, or Job-level) balance sheet wouldn't
   actually balance whenever value moved in from outside that unit. This
   script adds a single reciprocal "Inter-Unit Current Account" for exactly
   that purpose. See the worked example in the accompanying explanation for
   why one account (not separate "Due To"/"Due From" accounts) is used, and
   what that choice buys you at the consolidated level.

   Sections:
     1. New account: Inter-Unit Current Account
     2. New transaction type: Inter-Unit Transfer
     3. New permission: INTERUNIT_POST
     4. Tightened integrity: a job-tagged line must carry that job's own cost center
   ============================================================================ */

USE AccountingDB;
GO

/* ============================================================================
   1. NEW ACCOUNT: INTER-UNIT CURRENT ACCOUNT
   ============================================================================
   Used on BOTH sides of any inter-unit transfer, tagged per line to whichever
   unit that line belongs to (the existing BranchId/CostCenterId/JobId tags --
   no new columns needed). Declared as an Asset account, but by design its
   balance for a given unit can be a net debit (that unit is owed by the rest
   of the company) or a net credit (that unit owes the rest of the company) --
   report logic should present a net-credit balance under Liabilities, the
   same way a normal Asset account would. Every use of this account within a
   single inter-unit entry appears as an exactly offsetting Dr/Cr pair, so at
   the fully consolidated (unfiltered) level its net balance is always zero --
   it never leaks into a company-wide balance sheet, without needing any
   separate elimination step.
   ============================================================================ */

IF NOT EXISTS (SELECT 1 FROM ChartOfAccounts WHERE AccountCode = '1400')
BEGIN
    INSERT INTO ChartOfAccounts (AccountCode, AccountName, AccountTypeId, IsControlAccount, AllowDirectPosting)
    SELECT '1400', 'Inter-Unit Current Account', AccountTypeId, 1, 1
    FROM AccountTypes WHERE TypeName = 'Asset';
END
GO

/* ============================================================================
   2. NEW TRANSACTION TYPE
   ============================================================================ */

IF NOT EXISTS (SELECT 1 FROM TransactionTypes WHERE TypeName = 'Inter-Unit Transfer')
BEGIN
    INSERT INTO TransactionTypes (TypeName) VALUES ('Inter-Unit Transfer');
END
GO

/* ============================================================================
   3. NEW PERMISSION
   ============================================================================ */

IF NOT EXISTS (SELECT 1 FROM Permissions WHERE PermissionCode = 'INTERUNIT_POST')
BEGIN
    INSERT INTO Permissions (PermissionCode, Module, Description) VALUES
        ('INTERUNIT_POST', 'Accounting', 'Post transfers between Head Office, Branches, Cost Centers, and Jobs');
END
GO

IF NOT EXISTS (
    SELECT 1 FROM RolePermissions rp
    JOIN Roles r ON r.RoleId = rp.RoleId
    JOIN Permissions p ON p.PermissionId = rp.PermissionId
    WHERE r.RoleName = 'Admin' AND p.PermissionCode = 'INTERUNIT_POST'
)
BEGIN
    INSERT INTO RolePermissions (RoleId, PermissionId)
    SELECT (SELECT RoleId FROM Roles WHERE RoleName = 'Admin'), PermissionId
    FROM Permissions
    WHERE PermissionCode = 'INTERUNIT_POST';
END
GO

/* ============================================================================
   4. TIGHTENED INTEGRITY: JOB-TAGGED LINES MUST CARRY THEIR JOB'S COST CENTER
   ============================================================================
   Jobs.CostCenterId is NOT NULL -- every job unambiguously belongs to one
   cost center -- so a journal line tagged to a job should never leave the
   cost center ambiguous or, worse, inconsistent with that job's real one.
   This redefines the trigger added in script0001.sql to also check that,
   keeping the original branch-consistency check unchanged. (Modifying a
   trigger a later script itself created is a normal migration -- this does
   not edit script0001.sql's file, only the database object it created.)
   CREATE OR ALTER TRIGGER replaces the previous DROP TRIGGER + CREATE
   TRIGGER pair -- it redefines the trigger in place whether or not it
   already exists, which is what makes this script safe to re-run.
   ============================================================================ */

CREATE OR ALTER TRIGGER trg_JournalEntryLines_ValidateCostCenterBranch
ON JournalEntryLines
AFTER INSERT, UPDATE
AS
BEGIN
    SET NOCOUNT ON;

    -- (a) a line's cost center must belong to its effective branch (its own
    --     branch override, or the entry header's).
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

    -- (b) a line tagged to a job must carry that job's own cost center.
    IF EXISTS (
        SELECT 1
        FROM inserted i
        JOIN Jobs j ON j.JobId = i.JobId
        WHERE i.JobId IS NOT NULL
          AND (i.CostCenterId IS NULL OR i.CostCenterId <> j.CostCenterId)
    )
    BEGIN
        ROLLBACK TRANSACTION;
        THROW 51003, 'A journal line tagged to a job must carry that job''s own cost center.', 1;
    END
END;
GO