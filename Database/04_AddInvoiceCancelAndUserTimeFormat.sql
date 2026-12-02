/* =====================================================================
   Clinic Management System - Invoice cancellation audit + user time format
   ---------------------------------------------------------------------
   1) dbo.Users.TimeFormat
        NVARCHAR(5) NOT NULL default '12h'
        CHECK (TimeFormat IN (N'12h', N'24h'))

      The 12h / 24h preference is stored PER USER, so every account keeps
      its own clock format across logins and on every screen / printout.

   2) dbo.Invoices.CancelledBy
        INT NULL, foreign key to dbo.Users(UserID)

      The user who cancelled the invoice (receptionist or doctor). The
      existing Invoices.CancelReason keeps the mandatory reason.

   3) dbo.Invoices.CancelledDate
        DATETIME2(0) NULL

      The moment the invoice was cancelled (used by the financial report
      and the cancelled-invoice table).

   The script is idempotent: it can be executed on an existing database
   any number of times. No existing column, constraint or index is
   changed or dropped.

   Run it with:
        sqlcmd -S . -E -C -I -b -f 65001 -i "Database\04_AddInvoiceCancelAndUserTimeFormat.sql"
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
   1) dbo.Users.TimeFormat - personal 12h / 24h clock preference
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Users', N'TimeFormat') IS NULL
BEGIN
    ALTER TABLE dbo.Users
        ADD TimeFormat NVARCHAR(5) NOT NULL
            CONSTRAINT DF_Users_TimeFormat DEFAULT (N'12h');
    PRINT N'Column dbo.Users.TimeFormat added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Users.TimeFormat already exists.';
END
GO

/* Existing rows (and any legacy NULL) fall back to the 12-hour format. */
UPDATE dbo.Users
SET TimeFormat = N'12h'
WHERE TimeFormat IS NULL OR LTRIM(RTRIM(TimeFormat)) = N'';
GO

IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Users_TimeFormat')
BEGIN
    ALTER TABLE dbo.Users
        ADD CONSTRAINT CK_Users_TimeFormat CHECK (TimeFormat IN (N'12h', N'24h'));
    PRINT N'Check constraint CK_Users_TimeFormat added.';
END
ELSE
BEGIN
    PRINT N'Check constraint CK_Users_TimeFormat already exists.';
END
GO

/* ---------------------------------------------------------------------
   2) dbo.Invoices.CancelledBy - who cancelled the invoice
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Invoices', N'CancelledBy') IS NULL
BEGIN
    ALTER TABLE dbo.Invoices ADD CancelledBy INT NULL;
    PRINT N'Column dbo.Invoices.CancelledBy added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Invoices.CancelledBy already exists.';
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.foreign_keys WHERE name = N'FK_Invoices_CancelledBy_Users')
BEGIN
    ALTER TABLE dbo.Invoices
        ADD CONSTRAINT FK_Invoices_CancelledBy_Users
            FOREIGN KEY (CancelledBy) REFERENCES dbo.Users (UserID);
    PRINT N'Foreign key FK_Invoices_CancelledBy_Users added.';
END
ELSE
BEGIN
    PRINT N'Foreign key FK_Invoices_CancelledBy_Users already exists.';
END
GO

/* ---------------------------------------------------------------------
   3) dbo.Invoices.CancelledDate - when the invoice was cancelled
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Invoices', N'CancelledDate') IS NULL
BEGIN
    ALTER TABLE dbo.Invoices ADD CancelledDate DATETIME2(0) NULL;
    PRINT N'Column dbo.Invoices.CancelledDate added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Invoices.CancelledDate already exists.';
END
GO

/* ---------------------------------------------------------------------
   4) Backfill for invoices that were cancelled before this migration:
      the reason is known but the user / moment are not. The cancellation
      date falls back to the invoice date so the report always has a date.
   --------------------------------------------------------------------- */
UPDATE dbo.Invoices
SET CancelledDate = InvoiceDate
WHERE PaymentStatus = N'Cancelled'
  AND CancelledDate IS NULL;
GO

/* ---------------------------------------------------------------------
   5) Verification output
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
  AND c.name = N'TimeFormat';

SELECT  c.name          AS ColumnName,
        t.name          AS DataType,
        c.max_length    AS MaxLength,
        c.is_nullable   AS IsNullable
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.Invoices')
  AND c.name IN (N'CancelledBy', N'CancelledDate')
ORDER BY c.column_id;

SELECT  TimeFormat,
        COUNT(*) AS Users
FROM dbo.Users
GROUP BY TimeFormat;
GO
