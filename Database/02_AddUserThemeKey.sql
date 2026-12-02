/* =====================================================================
   Clinic Management System - Phase 10 (UI themes)
   ---------------------------------------------------------------------
   Adds the per-user theme preference:
        dbo.Users.ThemeKey NVARCHAR(30) NULL   -- Green | Graphite | Teal | Slate | Burgundy

   The script is idempotent: it can be executed on an existing database
   any number of times.

   Run it with:
        sqlcmd -S . -E -C -I -b -f 65001 -i "Database\02_AddUserThemeKey.sql"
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
   1) The column itself
   --------------------------------------------------------------------- */
IF COL_LENGTH(N'dbo.Users', N'ThemeKey') IS NULL
BEGIN
    ALTER TABLE dbo.Users ADD ThemeKey NVARCHAR(30) NULL;
    PRINT N'Column dbo.Users.ThemeKey added.';
END
ELSE
BEGIN
    PRINT N'Column dbo.Users.ThemeKey already exists.';
END
GO

/* ---------------------------------------------------------------------
   2) Existing users get the default theme ("Green")
   --------------------------------------------------------------------- */
UPDATE dbo.Users
SET ThemeKey = N'Green'
WHERE ThemeKey IS NULL OR LTRIM(RTRIM(ThemeKey)) = N'';
GO

/* ---------------------------------------------------------------------
   3) Default constraint for new rows
   --------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1
               FROM sys.default_constraints dc
               JOIN sys.columns c ON c.object_id = dc.parent_object_id
                                  AND c.column_id = dc.parent_column_id
               WHERE dc.parent_object_id = OBJECT_ID(N'dbo.Users')
                 AND c.name = N'ThemeKey')
BEGIN
    ALTER TABLE dbo.Users
        ADD CONSTRAINT DF_Users_ThemeKey DEFAULT (N'Green') FOR ThemeKey;
    PRINT N'Default constraint DF_Users_ThemeKey added.';
END
GO

/* ---------------------------------------------------------------------
   4) Allowed theme keys (kept in sync with ThemePresets)
   --------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.check_constraints WHERE name = N'CK_Users_ThemeKey')
BEGIN
    ALTER TABLE dbo.Users
        ADD CONSTRAINT CK_Users_ThemeKey CHECK (
            ThemeKey IS NULL OR ThemeKey IN (N'Green', N'Graphite', N'Teal', N'Slate', N'Burgundy'));
    PRINT N'Check constraint CK_Users_ThemeKey added.';
END
GO

/* ---------------------------------------------------------------------
   5) Verification output
   --------------------------------------------------------------------- */
SELECT  c.name            AS ColumnName,
        t.name            AS DataType,
        c.max_length      AS MaxLength,
        c.is_nullable     AS IsNullable,
        dc.name           AS DefaultConstraint
FROM sys.columns c
JOIN sys.types t ON t.user_type_id = c.user_type_id
LEFT JOIN sys.default_constraints dc ON dc.object_id = c.default_object_id
WHERE c.object_id = OBJECT_ID(N'dbo.Users')
  AND c.name = N'ThemeKey';

SELECT ThemeKey, COUNT(*) AS UsersCount
FROM dbo.Users
GROUP BY ThemeKey;
GO
