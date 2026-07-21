# Accounting API

A plug-and-play accounting and job-costing Web API for a multi-branch construction
company, built on .NET 6 with JWT authentication, permission-based (branch-scoped)
authorization, and a self-updating SQL Server database.

For the full endpoint reference, request/response shapes, and permission matrix, see
**API_DOCUMENTATION.docx**. This README covers getting the project running.

## Architecture at a glance

- **Hierarchy:** Company -> Branches -> Cost Centers -> Jobs. Head Office is
  simply the Branch row with `IsHeadOffice = 1` -- not a special table.
- **ASP.NET Core 6 Web API**, thin controllers over a service layer.
- **Dapper** (not EF Core) for data access -- the schema uses triggers, filtered
  indexes, and check constraints that don't map cleanly to EF migrations, and the
  reporting queries (ledger, trial balance, P&L, balance sheet) are hand-tuned SQL.
- **A custom SQL-script migration runner**, not EF Core Migrations -- per the project's
  original design choice. See "Migration workflow" below.
- **JWT Bearer authentication** with refresh-token rotation. Permission and a
  three-tier branch/cost-center access scope are computed at login and embedded
  in the access token.
- **Dynamic, permission-based authorization** -- policies like
  `Permission:JOURNAL_POST` are created on demand from whatever's in the
  `Permissions` table, so adding a new permission never requires a code change.

```
AccountingApi.sln
AccountingApi/
  Controllers/     Thin HTTP layer: routing, [Authorize] policies, branch-access checks
  Services/        Business logic: validation, transactions, the actual accounting rules
  Data/            Entity POCOs (Dapper row mapping) + the connection factory
  Dtos/            Request/response records
  Security/        JWT issuance, password hashing, permission-policy plumbing
  Migrations/      The startup migration runner + embedded .sql scripts
  Common/          Shared exceptions + the global exception-handling middleware
```

## Prerequisites

- .NET 6 SDK
- SQL Server (2019+) or Azure SQL, reachable from wherever you run the API
- A SQL login with enough rights to `CREATE DATABASE` (only needed the very first
  time -- see "Migration workflow")

## Configuration & secrets

**The connection string and JWT signing key are deliberately absent from
`appsettings.json`.** Both are secrets; neither should ever be committed. Supply
them one of these ways:

**Environment variables** (works everywhere -- shells, Docker, most PaaS):
```bash
export ConnectionStrings__Default="Server=localhost,1433;Database=AccountingDB;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;"
export Jwt__SigningKey="a-random-secret-at-least-32-characters-long"
```
(The double underscore `__` is ASP.NET Core's convention for mapping an environment
variable to a nested configuration key, i.e. `ConnectionStrings:Default`.)

**.NET User Secrets** (nicer for local development -- keeps secrets outside the repo
entirely, in your user profile):
```bash
cd AccountingApi
dotnet user-secrets set "ConnectionStrings:Default" "Server=localhost,1433;Database=AccountingDB;User Id=sa;Password=YourStrong!Passw0rd;TrustServerCertificate=True;"
dotnet user-secrets set "Jwt:SigningKey" "a-random-secret-at-least-32-characters-long"
```

**A local appsettings file** (git-ignored): copy
`appsettings.Development.json.example` to `appsettings.Development.json` and fill in
your values. `.gitignore` already excludes this exact filename.

If either secret is missing, the app throws a clear `InvalidOperationException` at
startup and refuses to run -- it will not silently start and fail on the first
request.

## Running it

```bash
cd AccountingApi
dotnet restore
dotnet run
```

On startup the API checks whether the `AccountingDB` database exists; if not, it
creates it, builds the full schema, and seeds a bootstrap login:

```
Username: admin
Password: Admin@12345
```

**Change this password immediately** (`POST /api/users/me/change-password`) in
any real deployment -- it's published in `script0004.sql`/`BasicSchema.sql` and
is not a secret. Swagger UI is available at `/swagger` and lets you paste a
bearer token in to try authenticated endpoints. A basic liveness/readiness
check is at `GET /api/health` (no auth required).

> **A note on this deliverable's verification.** This code was written in a
> sandboxed environment with no access to the NuGet registry and no .NET SDK
> installed, so `dotnet build` could not be run here. Every file was written and
> reviewed carefully by hand, and cross-checked with static analysis (interface/
> implementation completeness, SQL table/column names against the schema, DTO
> constructor arity, brace balance, and every account-code/transaction-type string
> referenced in code against the seed data) -- but a real `dotnet build` on your
> machine is the first thing to run, and the thing to trust over this note.

## Migration workflow

All schema changes live as numbered SQL scripts in
`AccountingApi/Migrations/Scripts/`:

```
script0000.sql   <- baseline: creates the database and the full initial schema
script0001.sql   <- adds Cost Centers (Branch -> Cost Center -> Job) and three-tier RBAC scoping
script0002.sql   <- adds the Inter-Unit Current Account and tightens cost-center/job integrity
script0003.sql   <- adds an index supporting as-of-date reporting
script0004.sql   <- seeds the Company row and a bootstrap admin login (admin / Admin@12345)
```

**On every startup**, `Migrations/MigrationRunner.cs`:
1. Checks whether the `AccountingDB` database exists (connecting to `master`).
2. If not, runs `script0000.sql` in full to create it.
3. Checks the `SchemaMigrations` table (created by `script0000.sql`) for which
   scripts have already been applied.
4. Runs any scripts not yet recorded there, in filename order, and records each as
   it completes.

**Rules for adding a migration:**
- Never edit a script that's already shipped -- add a new one (`script0001.sql`,
  then `script0002.sql`, ...). `SchemaMigrations` records a checksum of each
  script's content specifically to help you notice if a shipped script was edited
  after the fact.
- Every script must be valid to run against the exact schema state left by the
  script before it.
- Scripts are split on standalone `GO` lines (matching SQL Server tooling
  convention) and executed batch-by-batch on one connection.
- The scripts are embedded into the compiled assembly (see the `.csproj`), so they
  ship with the DLL and can't go missing on deployment.

**On multi-instance deployments:** the runner does not take a distributed lock. If
you scale to multiple API instances that could start simultaneously against a
brand-new database, run migrations as a separate release step instead of (or before)
starting multiple instances.

## Security model

- Login computes the **union of permissions** across every role a user holds, and a **three-tier branch/cost-center scope**: `"*"` (company-wide, if any role isn't scoped to a branch), a set of branch IDs (branch-wide access, granted by roles scoped to a branch with no cost center), and a separate set of specific cost-center IDs (granted by roles scoped to both a branch and a cost center). A user can hold any mix of all three.
- **This means a role or permission change doesn't take effect for an already-issued
  token** until the user's token is refreshed or they log in again. Access tokens
  are short-lived (20 minutes by default, see `Jwt:AccessTokenMinutes`) specifically
  to bound this staleness window.
- **Branch/cost-center scoping simplification:** endpoints that list data (jobs,
  journal entries, reports, ...) require a scoped user to pass an explicit
  `branchId`/`costCenterId`/`jobId` filter they have access to, rather than the
  server silently querying "any unit you have access to." This keeps every list
  query simple and predictable at the cost of a scoped user having to query one
  unit at a time. Company-wide users are unaffected.
- Cost-center-scoped access is checked via `ICurrentUser.EnsureCostCenterAccess`,
  which is satisfied by company-wide access, branch-wide access to that cost
  center's branch, or a grant for that exact cost center -- in that order.
- Refresh tokens are single-use (rotated on every refresh) and stored hashed
  (SHA-256), never in plaintext.
- Passwords are hashed with PBKDF2-HMAC-SHA256, 210,000 iterations, unique 16-byte
  salt per user.

## Report scoping

- **Ledger, Expense/Receipt Statement, Job Cost Sheet:** available at any level
  (business, branch, cost center, or job) via optional filters.
- **Trial Balance, Profit & Loss, Balance Sheet:** business/Head-Office level
  only. A cost center or branch doesn't hold its own cash, capital, or
  liabilities in this model -- Head Office does -- so these three (which list
  balance-sheet accounts) are only meaningful company-wide. They require
  company-wide access and take no branch/cost-center filter at all.
- **As-of-date reporting:** Trial Balance and Balance Sheet take an `asOfDate`;
  Profit & Loss and the Expense/Receipt Statement take a `fromDate`/`toDate`
  range. All of them filter `Status IN ('Posted', 'Reversed')`, not just
  `'Posted'` -- an entry that was posted and has since been reversed still
  counts for any date before its reversal took effect (the reversal is a
  separate, later-dated entry with exactly offsetting amounts, so once a
  report's window includes both, they net to zero on their own). Filtering to
  only `'Posted'` would silently drop transactions that were genuinely in
  effect on a historical date.

## Inter-unit transfers

`POST /api/inter-unit-transfers` moves cash between Head Office and a Branch, a
Cost Center, or a Job directly (skipping intermediate levels if needed), or
peer-to-peer. It posts a single 4-line entry using the Inter-Unit Current
Account (1400) on both sides, so each unit's own slice of the ledger stays
balanced on its own even though value crossed an organizational boundary. Each
side of the request names exactly one level (`BranchId`, `CostCenterId`, or
`JobId`); the server resolves the rest. See API_DOCUMENTATION.docx for the full
worked example and the reasoning behind using one reciprocal account rather
than separate "Due To"/"Due From" accounts.

## Notes

- **`LineNo` -> `LineNos`**: `JournalEntryLines.LineNo` was renamed to `LineNos`
  (and the matching C# property/JSON field) because `LineNo` caused a syntax
  error on SQL Server. Confirmed and fixed in `script0000.sql`.
- **Bootstrap admin**: see "Migration workflow" above (`script0004.sql`).

## Known limitations

- **Job cost breakdown is by GL account, not cost category.** Materials, labor, and
  other job charges all post to one "Work in Progress - Jobs" account (tagged by
  JobId). The job cost sheet report can show total cost and, while a job is open, a
  breakdown by account -- but not a "materials vs. labor vs. other" split. That
  would need either separate WIP sub-accounts or a cost-category dimension on
  `JournalEntryLines` -- a reasonable follow-up, not implemented here.
- **No distributed lock in the migration runner** (see above).
- **The reversal flow (`POST /api/journal-entries/{id}/reverse`) is one atomic
  database transaction** -- this was deliberately hardened during development (an
  earlier version composed multiple separate transactions and had a crash window);
  the current version inserts the reversing entry, posts it, links it back to the
  original, and marks the original Reversed, all inside a single transaction.
- **EntryNo format** is a fixed `JV-{year}-{id:D6}` pattern for every transaction
  type. A real deployment might want type-specific prefixes (e.g. `RCT-` for
  receipts); the current scheme guarantees uniqueness (it's derived from the
  identity column) but doesn't vary by type.

## Extending the API

- **New permission?** Add a row to the `Permissions` seed data (in a new migration
  script, not by editing `script0000.sql`) and use
  `[Authorize(Policy = PermissionPolicy.Name("YOUR_CODE"))]` on the controller
  action. No other code changes needed -- the policy is created dynamically.
- **New report?** Add a method to `IReportService`/`ReportService`, following the
  existing pattern: filter `JournalEntries.Status = 'Posted'`, resolve each line's
  effective branch as `COALESCE(JournalEntryLines.BranchId, JournalEntries.BranchId)`,
  and never write report output back to a table -- reports are always computed.
