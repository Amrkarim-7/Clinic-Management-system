/* =====================================================================
   Clinic Management System - Password recovery with a Recovery Key
   ---------------------------------------------------------------------
   Adds the recovery-key columns of dbo.Users:

        RecoveryKeyHash          NVARCHAR(200) NULL   -- PBKDF2 hash (Base64)
        RecoveryKeySalt          NVARCHAR(200) NULL   -- random salt (Base64)
        RecoveryFailedAttempts   INT           NOT NULL default 0
        RecoveryLockoutUntil     DATETIME2(0)  NULL

   Only Doctor and SuperAdmin accounts receive a recovery key; a
   Receptionist keeps all four columns NULL / 0 (his password is reset by
   the doctor from the Users screen).

   The script is idempotent: it can be executed on an existing database
   any number of times. No existing column, constraint or index is
   changed or dropped.

   Run it with:
        sqlcmd -S . -E -C -I -b -f 65001 -i "Database\03_AddUserRecoveryKey.sql"
   ===================================================================== */

SET NOCOUNT ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_NULLS ON;
GO

IF DB_ID(N'ClinicDB') IS NULL
BEGIN
    RAISERROR(N'Database ClinicDB does not exist. Run Database\01_CreateDatabase.sql first.', 16, 1);
    RETURN;
END
GO

USE ClinicDB;
GO

/* ---------------------------------------------------------------------
   1) RecoveryKeyHash - PBKDF2 hash of the recovery key (prefixed with
      the same 150 000 iterations / SHA256 policy as the passwords)
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Users', N'RecoveryKeyHash') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD RecoveryKeyHash NVARCHAR(200) NULL;
    PRINT N'Column dbo.Users.RecoveryKeyHash added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Users.RecoveryKeyHash already exists.';
END
GO

/* ---------------------------------------------------------------------
   2) RecoveryKeySalt - per-user random salt (Base64)
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Users', N'RecoveryKeySalt') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD RecoveryKeySalt NVARCHAR(200) NULL;
    PRINT N'Column dbo.Users.RecoveryKeySalt added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Users.RecoveryKeySalt already exists.';
END
GO

/* ---------------------------------------------------------------------
   3) RecoveryFailedAttempts - wrong recovery keys in a row
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Users', N'RecoveryFailedAttempts') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD RecoveryFailedAttempts INT NOT NULL
            CONSTRAINT DF_Users_RecoveryFailedAttempts DEFAULT (0);
    PRINT N'Column dbo.Users.RecoveryFailedAttempts added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Users.RecoveryFailedAttempts already exists.';
END
GO

/* ---------------------------------------------------------------------
   4) RecoveryLockoutUntil - end of the 15-minute recovery lockout
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Users', N'RecoveryLockoutUntil') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD RecoveryLockoutUntil DATETIME2(0) NULL;
    PRINT N'Column dbo.Users.RecoveryLockoutUntil added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Users.RecoveryLockoutUntil already exists.';
END
GO

/* ---------------------------------------------------------------------
   5) The counter can never be negative
   --------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Users_RecoveryFailedAttempts')
BEGIN
    ALTER TABLE dbo.Users
        ADD CONSTRAINT CK_Users_RecoveryFailedAttempts CHECK (RecoveryFailedAttempts >= 0);
    PRINT N'Check constraint CK_Users_RecoveryFailedAttempts added.';
END
GO

/* ---------------------------------------------------------------------
   6) Backfill: every existing row gets a valid counter
   --------------------------------------------------------------------- */
UPDATE dbo.Users
SET RecoveryFailedAttempts = 0
WHERE RecoveryFailedAttempts IS NULL;
GO

/* ---------------------------------------------------------------------
   7) Verification output
   --------------------------------------------------------------------- */
SELECT  c.name          AS ColumnName,
        t.name          AS DataType,
        c.max_length    AS MaxLength,
        c.is_nullable   AS IsNullable,
        dc.name         AS DefaultConstraint
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
LEFT JOIN sys.default_constraints dc ON dc.object_id = c.default_object_id
WHERE c.object_id = OBJECT_ID(N'dbo.Users')
  AND c.name IN (N'RecoveryKeyHash', N'RecoveryKeySalt',
                 N'RecoveryFailedAttempts', N'RecoveryLockoutUntil')
ORDER BY c.column_id;
GO

SELECT  Role,
        COUNT(*)                                                          AS Users,
        SUM(CASE WHEN RecoveryKeyHash IS NULL THEN 1 ELSE 0 END)          AS WithoutKey,
        SUM(CASE WHEN RecoveryKeyHash IS NOT NULL THEN 1 ELSE 0 END)      AS WithKey
FROM dbo.Users
GROUP BY Role;
GO
