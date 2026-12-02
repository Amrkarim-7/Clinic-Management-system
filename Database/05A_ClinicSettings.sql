/* ============================================================================
   Clinic Management System - Stage 5, part A
   Clinic settings: public profile data, media, working shifts, record sources.

   This script is IDEMPOTENT: it can be executed repeatedly on the same database
   without errors and without duplicating rows or constraints.

   It does NOT change any existing column and does NOT touch the base script
   Database\01_CreateDatabase.sql. It only ADDS:
     1) new nullable columns on dbo.Clinics (Phone is added only when missing),
     2) dbo.ClinicMedia        (up to 4 images per clinic, validated in the BLL),
     3) dbo.ClinicScheduleShift (shift 1 / shift 2 per day; no row = day off),
        plus a migration of the legacy dbo.ClinicSchedule table when it exists,
     4) dbo.Appointments.Source / dbo.Patients.Source (Internal | Web),
     5) the updated status CHECK constraint of dbo.Appointments so that
        'PendingConfirmation' is accepted (existing flows ignore it).

   Run with:
     sqlcmd -S . -E -C -I -b -f 65001 -i "Database\05A_ClinicSettings.sql"
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;
SET QUOTED_IDENTIFIER ON;
GO

IF DB_ID(N'ClinicDB') IS NULL
BEGIN
    RAISERROR(N'Database ClinicDB does not exist. Run Database\01_CreateDatabase.sql first.', 16, 1);
    RETURN;
END
GO

USE ClinicDB;
GO

/* ============================================================================
   1) dbo.Clinics - general information, location, prices, doctor profile
   ============================================================================ */

/* Phone already exists in the Phase 1 schema; add it only when a very old
   database does not have it (the instruction says "if missing"). */
IF COL_LENGTH(N'dbo.Clinics', N'Phone') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD Phone NVARCHAR(30) NULL;
    PRINT 'Column dbo.Clinics.Phone added.';
END
GO

/* Binary logo stored in the database (LogoPath is kept untouched). */
IF COL_LENGTH(N'dbo.Clinics', N'LogoData') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD LogoData VARBINARY(MAX) NULL;
    PRINT 'Column dbo.Clinics.LogoData added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'LogoContentType') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD LogoContentType NVARCHAR(100) NULL;
    PRINT 'Column dbo.Clinics.LogoContentType added.';
END
GO

/* Detailed address text for the public booking page (the old Address stays). */
IF COL_LENGTH(N'dbo.Clinics', N'AddressText') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD AddressText NVARCHAR(500) NULL;
    PRINT 'Column dbo.Clinics.AddressText added.';
END
GO

/* Google location / rating information. */
IF COL_LENGTH(N'dbo.Clinics', N'GoogleMapsUrl') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD GoogleMapsUrl NVARCHAR(500) NULL;
    PRINT 'Column dbo.Clinics.GoogleMapsUrl added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'Latitude') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD Latitude DECIMAL(9,6) NULL;
    PRINT 'Column dbo.Clinics.Latitude added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'Longitude') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD Longitude DECIMAL(9,6) NULL;
    PRINT 'Column dbo.Clinics.Longitude added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'GooglePlaceId') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD GooglePlaceId NVARCHAR(200) NULL;
    PRINT 'Column dbo.Clinics.GooglePlaceId added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'GoogleRating') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD GoogleRating DECIMAL(2,1) NULL;
    PRINT 'Column dbo.Clinics.GoogleRating added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'GoogleReviewCount') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD GoogleReviewCount INT NULL;
    PRINT 'Column dbo.Clinics.GoogleReviewCount added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'GoogleRatingSyncedAt') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD GoogleRatingSyncedAt DATETIME2(0) NULL;
    PRINT 'Column dbo.Clinics.GoogleRatingSyncedAt added.';
END
GO

/* Prices displayed / used by the booking website later. */
IF COL_LENGTH(N'dbo.Clinics', N'ExamPrice') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD ExamPrice DECIMAL(10,2) NULL;
    PRINT 'Column dbo.Clinics.ExamPrice added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'FollowUpPrice') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD FollowUpPrice DECIMAL(10,2) NULL;
    PRINT 'Column dbo.Clinics.FollowUpPrice added.';
END
GO

/* Appointment slot length in minutes (5 .. 120, default 15). */
IF COL_LENGTH(N'dbo.Clinics', N'SlotMinutes') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics
        ADD SlotMinutes INT NOT NULL
            CONSTRAINT DF_Clinics_SlotMinutes DEFAULT (15);
    PRINT 'Column dbo.Clinics.SlotMinutes added (NOT NULL, default 15).';
END
GO

/* Doctor public profile. */
IF COL_LENGTH(N'dbo.Clinics', N'DoctorBio') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD DoctorBio NVARCHAR(MAX) NULL;
    PRINT 'Column dbo.Clinics.DoctorBio added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'DoctorSpecialty') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD DoctorSpecialty NVARCHAR(200) NULL;
    PRINT 'Column dbo.Clinics.DoctorSpecialty added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'DoctorExperience') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD DoctorExperience NVARCHAR(MAX) NULL;
    PRINT 'Column dbo.Clinics.DoctorExperience added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'DoctorPhotoData') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD DoctorPhotoData VARBINARY(MAX) NULL;
    PRINT 'Column dbo.Clinics.DoctorPhotoData added.';
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'DoctorPhotoContentType') IS NULL
BEGIN
    ALTER TABLE dbo.Clinics ADD DoctorPhotoContentType NVARCHAR(100) NULL;
    PRINT 'Column dbo.Clinics.DoctorPhotoContentType added.';
END
GO

/* Slot length rule. The constraint is dropped / recreated so a changed range
   in the future is applied by re-running this same script. */
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Clinics')
             AND name = N'CK_Clinics_SlotMinutes')
BEGIN
    ALTER TABLE dbo.Clinics DROP CONSTRAINT CK_Clinics_SlotMinutes;
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'SlotMinutes') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.Clinics')
                     AND name = N'CK_Clinics_SlotMinutes')
BEGIN
    ALTER TABLE dbo.Clinics
        ADD CONSTRAINT CK_Clinics_SlotMinutes CHECK (SlotMinutes BETWEEN 5 AND 120);
    PRINT 'Check constraint CK_Clinics_SlotMinutes created (5..120).';
END
GO

/* Google rating sanity + review counter are kept inside their real ranges. */
IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Clinics')
             AND name = N'CK_Clinics_GoogleRating')
BEGIN
    ALTER TABLE dbo.Clinics DROP CONSTRAINT CK_Clinics_GoogleRating;
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'GoogleRating') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.Clinics')
                     AND name = N'CK_Clinics_GoogleRating')
BEGIN
    ALTER TABLE dbo.Clinics
        ADD CONSTRAINT CK_Clinics_GoogleRating
            CHECK (GoogleRating IS NULL OR (GoogleRating >= 0 AND GoogleRating <= 5));
    PRINT 'Check constraint CK_Clinics_GoogleRating created (0..5).';
END
GO

IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Clinics')
             AND name = N'CK_Clinics_GoogleReviewCount')
BEGIN
    ALTER TABLE dbo.Clinics DROP CONSTRAINT CK_Clinics_GoogleReviewCount;
END
GO

IF COL_LENGTH(N'dbo.Clinics', N'GoogleReviewCount') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.Clinics')
                     AND name = N'CK_Clinics_GoogleReviewCount')
BEGIN
    ALTER TABLE dbo.Clinics
        ADD CONSTRAINT CK_Clinics_GoogleReviewCount
            CHECK (GoogleReviewCount IS NULL OR GoogleReviewCount >= 0);
    PRINT 'Check constraint CK_Clinics_GoogleReviewCount created (>= 0).';
END
GO

/* ============================================================================
   2) dbo.ClinicMedia - up to 4 public images per clinic
   ============================================================================ */

IF OBJECT_ID(N'dbo.ClinicMedia', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ClinicMedia
    (
        MediaID      INT             IDENTITY(1,1) NOT NULL,
        ClinicID     INT             NOT NULL,
        SortOrder    INT             NOT NULL,
        FileName     NVARCHAR(255)   NOT NULL,
        ContentType  NVARCHAR(100)   NOT NULL,
        FileData     VARBINARY(MAX)  NOT NULL,
        UploadedAt   DATETIME2(0)    NOT NULL
            CONSTRAINT DF_ClinicMedia_UploadedAt DEFAULT (SYSDATETIME()),

        CONSTRAINT PK_ClinicMedia PRIMARY KEY CLUSTERED (MediaID),
        CONSTRAINT FK_ClinicMedia_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID) ON DELETE CASCADE,
        CONSTRAINT UQ_ClinicMedia_Clinic_SortOrder UNIQUE (ClinicID, SortOrder),
        CONSTRAINT CK_ClinicMedia_SortOrder CHECK (SortOrder BETWEEN 1 AND 4),
        CONSTRAINT CK_ClinicMedia_ContentType
            CHECK (ContentType IN (N'image/jpeg', N'image/png'))
    );

    CREATE INDEX IX_ClinicMedia_ClinicID
        ON dbo.ClinicMedia (ClinicID, SortOrder);

    PRINT 'Table dbo.ClinicMedia created.';
END
GO

/* Repair guards for a table created by an older / partial run. */
IF OBJECT_ID(N'dbo.ClinicMedia', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.objects
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicMedia')
                     AND name = N'UQ_ClinicMedia_Clinic_SortOrder')
BEGIN
    ALTER TABLE dbo.ClinicMedia
        ADD CONSTRAINT UQ_ClinicMedia_Clinic_SortOrder UNIQUE (ClinicID, SortOrder);
END
GO

IF OBJECT_ID(N'dbo.ClinicMedia', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicMedia')
                     AND name = N'CK_ClinicMedia_SortOrder')
BEGIN
    ALTER TABLE dbo.ClinicMedia
        ADD CONSTRAINT CK_ClinicMedia_SortOrder CHECK (SortOrder BETWEEN 1 AND 4);
END
GO

IF OBJECT_ID(N'dbo.ClinicMedia', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicMedia')
                     AND name = N'CK_ClinicMedia_ContentType')
BEGIN
    ALTER TABLE dbo.ClinicMedia
        ADD CONSTRAINT CK_ClinicMedia_ContentType
            CHECK (ContentType IN (N'image/jpeg', N'image/png'));
END
GO

IF OBJECT_ID(N'dbo.ClinicMedia', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.indexes
                   WHERE object_id = OBJECT_ID(N'dbo.ClinicMedia')
                     AND name = N'IX_ClinicMedia_ClinicID')
BEGIN
    CREATE INDEX IX_ClinicMedia_ClinicID
        ON dbo.ClinicMedia (ClinicID, SortOrder);
END
GO

/* ============================================================================
   3) dbo.ClinicScheduleShift - working hours per day and per shift
      DayOfWeek: 0 = Sunday ... 6 = Saturday (System.DayOfWeek values).
      A day without rows is a day off.
      A clinic without any row keeps the legacy behaviour (08:00 - 21:45).
   ============================================================================ */

IF OBJECT_ID(N'dbo.ClinicScheduleShift', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.ClinicScheduleShift
    (
        ShiftID      INT          IDENTITY(1,1) NOT NULL,
        ClinicID     INT          NOT NULL,
        DayOfWeek    INT          NOT NULL,
        ShiftNumber  INT          NOT NULL,
        OpenTime     TIME(0)      NOT NULL,
        CloseTime    TIME(0)      NOT NULL,

        CONSTRAINT PK_ClinicScheduleShift PRIMARY KEY CLUSTERED (ShiftID),
        CONSTRAINT FK_ClinicScheduleShift_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID) ON DELETE CASCADE,
        CONSTRAINT UQ_ClinicScheduleShift_Clinic_Day_Shift
            UNIQUE (ClinicID, DayOfWeek, ShiftNumber),
        CONSTRAINT CK_ClinicScheduleShift_DayOfWeek CHECK (DayOfWeek BETWEEN 0 AND 6),
        CONSTRAINT CK_ClinicScheduleShift_ShiftNumber CHECK (ShiftNumber IN (1, 2)),
        CONSTRAINT CK_ClinicScheduleShift_Times CHECK (CloseTime > OpenTime)
    );

    CREATE INDEX IX_ClinicScheduleShift_ClinicID
        ON dbo.ClinicScheduleShift (ClinicID, DayOfWeek, ShiftNumber);

    PRINT 'Table dbo.ClinicScheduleShift created.';
END
GO

/* Repair guards for a table created by an older / partial run. */
IF OBJECT_ID(N'dbo.ClinicScheduleShift', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.objects
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicScheduleShift')
                     AND name = N'UQ_ClinicScheduleShift_Clinic_Day_Shift')
BEGIN
    ALTER TABLE dbo.ClinicScheduleShift
        ADD CONSTRAINT UQ_ClinicScheduleShift_Clinic_Day_Shift
            UNIQUE (ClinicID, DayOfWeek, ShiftNumber);
END
GO

IF OBJECT_ID(N'dbo.ClinicScheduleShift', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicScheduleShift')
                     AND name = N'CK_ClinicScheduleShift_DayOfWeek')
BEGIN
    ALTER TABLE dbo.ClinicScheduleShift
        ADD CONSTRAINT CK_ClinicScheduleShift_DayOfWeek CHECK (DayOfWeek BETWEEN 0 AND 6);
END
GO

IF OBJECT_ID(N'dbo.ClinicScheduleShift', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicScheduleShift')
                     AND name = N'CK_ClinicScheduleShift_ShiftNumber')
BEGIN
    ALTER TABLE dbo.ClinicScheduleShift
        ADD CONSTRAINT CK_ClinicScheduleShift_ShiftNumber CHECK (ShiftNumber IN (1, 2));
END
GO

IF OBJECT_ID(N'dbo.ClinicScheduleShift', N'U') IS NOT NULL
   AND NOT EXISTS (SELECT 1 FROM sys.check_constraints
                   WHERE parent_object_id = OBJECT_ID(N'dbo.ClinicScheduleShift')
                     AND name = N'CK_ClinicScheduleShift_Times')
BEGIN
    ALTER TABLE dbo.ClinicScheduleShift
        ADD CONSTRAINT CK_ClinicScheduleShift_Times CHECK (CloseTime > OpenTime);
END
GO

/* ----------------------------------------------------------------------------
   Legacy migration: dbo.ClinicSchedule (one row per day) -> shift 1.
   The old table is only read, never dropped. The migration is skipped for a
   clinic that already has at least one shift row, so re-running the script can
   never resurrect a day that was intentionally removed later.
   ---------------------------------------------------------------------------- */
IF OBJECT_ID(N'dbo.ClinicSchedule', N'U') IS NOT NULL
   AND COL_LENGTH(N'dbo.ClinicSchedule', N'ClinicID')  IS NOT NULL
   AND COL_LENGTH(N'dbo.ClinicSchedule', N'DayOfWeek') IS NOT NULL
   AND COL_LENGTH(N'dbo.ClinicSchedule', N'OpenTime')  IS NOT NULL
   AND COL_LENGTH(N'dbo.ClinicSchedule', N'CloseTime') IS NOT NULL
BEGIN
    DECLARE @legacySql NVARCHAR(MAX);
    DECLARE @hasIsClosed BIT =
        CASE WHEN COL_LENGTH(N'dbo.ClinicSchedule', N'IsClosed') IS NOT NULL THEN 1 ELSE 0 END;

    SET @legacySql = N'
INSERT INTO dbo.ClinicScheduleShift (ClinicID, DayOfWeek, ShiftNumber, OpenTime, CloseTime)
SELECT s.ClinicID,
       s.DayOfWeek,
       1,
       s.OpenTime,
       s.CloseTime
FROM dbo.ClinicSchedule AS s
INNER JOIN dbo.Clinics AS c ON c.ClinicID = s.ClinicID
WHERE s.ClinicID IS NOT NULL
  AND s.DayOfWeek BETWEEN 0 AND 6
  AND s.OpenTime IS NOT NULL
  AND s.CloseTime IS NOT NULL
  AND s.CloseTime > s.OpenTime
  AND NOT EXISTS (
        SELECT 1
        FROM dbo.ClinicScheduleShift AS x
        WHERE x.ClinicID = s.ClinicID
      )';

    IF @hasIsClosed = 1
        SET @legacySql = @legacySql + N'
  AND s.IsClosed = 0';

    EXEC sys.sp_executesql @legacySql;
    PRINT 'Legacy dbo.ClinicSchedule rows migrated into shift 1 (when present).';
END
GO

/* ============================================================================
   4) Record sources: Internal / Web for appointments and patients
   ============================================================================ */

IF COL_LENGTH(N'dbo.Appointments', N'Source') IS NULL
BEGIN
    ALTER TABLE dbo.Appointments
        ADD Source NVARCHAR(10) NOT NULL
            CONSTRAINT DF_Appointments_Source DEFAULT (N'Internal') WITH VALUES;
    PRINT 'Column dbo.Appointments.Source added (NOT NULL, default Internal).';
END
GO

IF COL_LENGTH(N'dbo.Patients', N'Source') IS NULL
BEGIN
    ALTER TABLE dbo.Patients
        ADD Source NVARCHAR(10) NOT NULL
            CONSTRAINT DF_Patients_Source DEFAULT (N'Internal') WITH VALUES;
    PRINT 'Column dbo.Patients.Source added (NOT NULL, default Internal).';
END
GO

IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Appointments')
             AND name = N'CK_Appointments_Source')
BEGIN
    ALTER TABLE dbo.Appointments DROP CONSTRAINT CK_Appointments_Source;
END
GO

ALTER TABLE dbo.Appointments
    ADD CONSTRAINT CK_Appointments_Source CHECK (Source IN (N'Internal', N'Web'));
PRINT 'Check constraint CK_Appointments_Source created.';
GO

IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Patients')
             AND name = N'CK_Patients_Source')
BEGIN
    ALTER TABLE dbo.Patients DROP CONSTRAINT CK_Patients_Source;
END
GO

ALTER TABLE dbo.Patients
    ADD CONSTRAINT CK_Patients_Source CHECK (Source IN (N'Internal', N'Web'));
PRINT 'Check constraint CK_Patients_Source created.';
GO

/* Indexes for the future public booking API (filter appointments by source). */
IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.Appointments')
                 AND name = N'IX_Appointments_Clinic_Source')
BEGIN
    CREATE INDEX IX_Appointments_Clinic_Source
        ON dbo.Appointments (ClinicID, Source, AppointmentDate);
END
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes
               WHERE object_id = OBJECT_ID(N'dbo.Patients')
                 AND name = N'IX_Patients_Clinic_Source')
BEGIN
    CREATE INDEX IX_Patients_Clinic_Source
        ON dbo.Patients (ClinicID, Source, CreatedDate);
END
GO

/* ============================================================================
   5) Appointment status: allow 'PendingConfirmation' (web bookings)
      The existing constraint name is kept (CK_Appointments_Status). Any other
      CHECK constraint of dbo.Appointments whose definition references Status is
      dropped first, so the script also repairs a manually named constraint.
   ============================================================================ */
DECLARE @statusConstraint SYSNAME;
DECLARE @dropSql NVARCHAR(MAX);

WHILE 1 = 1
BEGIN
    SELECT TOP (1) @statusConstraint = cc.name
    FROM sys.check_constraints AS cc
    WHERE cc.parent_object_id = OBJECT_ID(N'dbo.Appointments')
      AND cc.name <> N'CK_Appointments_Status'
      AND cc.definition LIKE N'%Status%';

    IF @statusConstraint IS NULL
        BREAK;

    SET @dropSql = N'ALTER TABLE dbo.Appointments DROP CONSTRAINT ' + QUOTENAME(@statusConstraint);
    EXEC sys.sp_executesql @dropSql;
    SET @statusConstraint = NULL;
END

IF EXISTS (SELECT 1 FROM sys.check_constraints
           WHERE parent_object_id = OBJECT_ID(N'dbo.Appointments')
             AND name = N'CK_Appointments_Status')
BEGIN
    ALTER TABLE dbo.Appointments DROP CONSTRAINT CK_Appointments_Status;
END

ALTER TABLE dbo.Appointments
    ADD CONSTRAINT CK_Appointments_Status
        CHECK (Status IN (N'Booked', N'CheckedIn', N'Completed',
                          N'Cancelled', N'NoShow', N'PendingConfirmation'));
PRINT 'Check constraint CK_Appointments_Status updated (PendingConfirmation allowed).';
GO

/* ============================================================================
   6) Verification output
   ============================================================================ */
PRINT '--- 05A verification: dbo.Clinics new columns ---';
SELECT c.name AS ColumnName,
       t.name AS DataType,
       c.max_length AS MaxLength,
       c.precision AS NumericPrecision,
       c.scale AS NumericScale,
       c.is_nullable AS IsNullable
FROM sys.columns AS c
INNER JOIN sys.types AS t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.Clinics')
  AND c.name IN (N'Phone', N'LogoData', N'LogoContentType', N'AddressText',
                 N'GoogleMapsUrl', N'Latitude', N'Longitude', N'GooglePlaceId',
                 N'GoogleRating', N'GoogleReviewCount', N'GoogleRatingSyncedAt',
                 N'ExamPrice', N'FollowUpPrice', N'SlotMinutes',
                 N'DoctorBio', N'DoctorSpecialty', N'DoctorExperience',
                 N'DoctorPhotoData', N'DoctorPhotoContentType')
ORDER BY c.column_id;

PRINT '--- 05A verification: new tables ---';
SELECT name AS TableName
FROM sys.tables
WHERE name IN (N'ClinicMedia', N'ClinicScheduleShift')
ORDER BY name;

PRINT '--- 05A verification: dbo.ClinicMedia columns ---';
SELECT c.name AS ColumnName, t.name AS DataType, c.is_nullable AS IsNullable
FROM sys.columns AS c
INNER JOIN sys.types AS t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.ClinicMedia')
ORDER BY c.column_id;

PRINT '--- 05A verification: dbo.ClinicScheduleShift columns ---';
SELECT c.name AS ColumnName, t.name AS DataType, c.is_nullable AS IsNullable
FROM sys.columns AS c
INNER JOIN sys.types AS t ON t.user_type_id = c.user_type_id
WHERE c.object_id = OBJECT_ID(N'dbo.ClinicScheduleShift')
ORDER BY c.column_id;

PRINT '--- 05A verification: check constraints ---';
SELECT OBJECT_NAME(parent_object_id) AS TableName, name AS ConstraintName, definition
FROM sys.check_constraints
WHERE parent_object_id IN (OBJECT_ID(N'dbo.Clinics'),
                           OBJECT_ID(N'dbo.ClinicMedia'),
                           OBJECT_ID(N'dbo.ClinicScheduleShift'),
                           OBJECT_ID(N'dbo.Appointments'),
                           OBJECT_ID(N'dbo.Patients'))
  AND (name LIKE N'CK_Clinics_%'
       OR name LIKE N'CK_ClinicMedia_%'
       OR name LIKE N'CK_ClinicScheduleShift_%'
       OR name LIKE N'CK_Appointments_Source'
       OR name LIKE N'CK_Appointments_Status'
       OR name LIKE N'CK_Patients_Source')
ORDER BY TableName, ConstraintName;

PRINT '--- 05A verification: source columns and values ---';
SELECT 'Appointments' AS TableName, Source, COUNT(*) AS TotalRows
FROM dbo.Appointments GROUP BY Source
UNION ALL
SELECT 'Patients', Source, COUNT(*)
FROM dbo.Patients GROUP BY Source;

PRINT '05A_ClinicSettings.sql completed.';
GO
