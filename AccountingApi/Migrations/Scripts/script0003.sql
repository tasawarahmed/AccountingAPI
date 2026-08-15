/* ============================================================================
   ACCOUNTING & JOB COSTING SYSTEM
   Database Schema (Microsoft SQL Server / T-SQL)

   MIGRATION: script0003.sql
   -------------------------
   Adds one index. No table, column, or constraint changes -- EntryDate
   already exists and is exactly what as-of-date reporting (trial balance,
   P&L, balance sheet "as on" an arbitrary historical date) needs; there was
   simply no index supporting the (Status, EntryDate) filter every one of
   those reports now runs as its primary query shape:

       WHERE Status IN ('Posted', 'Reversed') AND EntryDate <= @asOfDate

   (Both statuses, not just 'Posted' -- an entry that was posted and has
   since been reversed still counts for any as-of-date before its reversal
   took effect. See the report-layer note accompanying this migration.)
   ============================================================================ */

USE AccountingDB;
GO

/* ============================================================================
   1. AS-OF-DATE COVERING INDEX
   ============================================================================
   Leading columns (Status, EntryDate) support an equality-then-range seek
   for the filter above; the INCLUDE columns let a query that also needs
   BranchId/PeriodId/TransactionTypeId (as every report does, for its
   optional filters) satisfy those from the index alone, without a lookup
   back to the base table.
   ============================================================================ */

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_JournalEntries_StatusEntryDate' AND object_id = OBJECT_ID(N'JournalEntries'))
BEGIN
    CREATE INDEX IX_JournalEntries_StatusEntryDate
        ON JournalEntries(Status, EntryDate)
        INCLUDE (BranchId, PeriodId, TransactionTypeId);
END
GO