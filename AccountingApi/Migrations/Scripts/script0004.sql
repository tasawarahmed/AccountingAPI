/* ============================================================================
   ACCOUNTING & JOB COSTING SYSTEM
   Database Schema (Microsoft SQL Server / T-SQL)

   MIGRATION: script0004.sql
   -------------------------
   Seeds the two rows needed to use the API at all: the Company itself (there
   is only ever one), and a bootstrap admin user with a company-wide Admin
   role assignment. Without this, there is no way to log in and no way to
   create the first user through the API (creating a user requires
   USER_MANAGE, which requires already being authenticated).

   Bootstrap login:
       Username: admin
       Password: Admin@12345

   Change this password immediately after first login
   (POST /api/users/me/change-password) in any real deployment -- it is
   published in this file and is not a secret.

   Already idempotent as originally written -- both blocks below are guarded
   by IF NOT EXISTS, so no changes were needed here.
   ============================================================================ */

USE AccountingDB;
GO

IF NOT EXISTS (SELECT 1 FROM Company)
BEGIN
    INSERT INTO Company (CompanyName, BaseCurrency, FiscalYearStartMonth)
    VALUES ('My Company', 'PKR', 7);
END
GO

IF NOT EXISTS (SELECT 1 FROM Users WHERE Username = 'admin')
BEGIN
    -- PBKDF2-HMAC-SHA256, 210,000 iterations, 16-byte salt, 32-byte hash --
    -- identical algorithm and parameters to Security/PasswordHasher.cs, so
    -- the API's normal login path verifies this exactly like any other user.
    INSERT INTO Users (Username, Email, PasswordHash, PasswordSalt, FullName, IsActive)
    VALUES (
        'admin',
        'admin@example.com',
        0x5E7FA12368B68413FBD51F4B5552C8A0B60F0263FBBB500E9537E392DD7DFF3D,
        0x5754E0E5A7E9E744444F2F70A0F34E42,
        'Bootstrap Administrator',
        1
    );

    INSERT INTO UserRoles (UserId, RoleId, BranchId, CostCenterId)
    SELECT u.UserId, r.RoleId, NULL, NULL
    FROM Users u, Roles r
    WHERE u.Username = 'admin' AND r.RoleName = 'Admin';
END
GO