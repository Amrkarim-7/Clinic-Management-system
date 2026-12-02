/* ============================================================================
   Clinic Management System - Phase 1
   File      : /Database/01_CreateDatabase.sql
   Purpose   : Create ClinicDB (Arabic_CI_AS), all tables, indexes, constraints,
               stored procedures (usp_CreateInvoice, usp_Dashboard) and seed data.
   Notes     : - The script is IDEMPOTENT: it can be executed many times safely.
               - All text columns are NVARCHAR (Arabic support).
               - Run with:  sqlcmd -S . -E -i "01_CreateDatabase.sql" -f 65001
                 (-f 65001 is required so Arabic literals are read as UTF-8)
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT OFF;
GO

/* ---------------------------------------------------------------------------
   1) CREATE DATABASE
   --------------------------------------------------------------------------- */
IF DB_ID(N'ClinicDB') IS NULL
BEGIN
    PRINT 'Creating database ClinicDB with collation Arabic_CI_AS ...';
    CREATE DATABASE [ClinicDB] COLLATE Arabic_CI_AS;
END
ELSE
BEGIN
    PRINT 'Database ClinicDB already exists.';
END
GO

/* Make sure the database collation is the requested one (best effort). */
IF CONVERT(sysname, DATABASEPROPERTYEX(N'ClinicDB', 'Collation')) <> N'Arabic_CI_AS'
BEGIN
    BEGIN TRY
        ALTER DATABASE [ClinicDB] COLLATE Arabic_CI_AS;
        PRINT 'Database collation changed to Arabic_CI_AS.';
    END TRY
    BEGIN CATCH
        PRINT 'WARNING: could not change database collation: ' + ERROR_MESSAGE();
    END CATCH
END
GO

USE [ClinicDB];
GO

/* Required SET options.
   QUOTED_IDENTIFIER ON is mandatory for PERSISTED computed columns and for
   correct metadata of the stored procedures. These are session settings and
   are inherited by every following batch of this script. */
SET ANSI_NULLS ON;
SET QUOTED_IDENTIFIER ON;
SET ANSI_PADDING ON;
SET ANSI_WARNINGS ON;
SET ARITHABORT ON;
SET CONCAT_NULL_YIELDS_NULL ON;
SET NUMERIC_ROUNDABORT OFF;
GO

/* ---------------------------------------------------------------------------
   2) TABLES  (created in dependency order)
   --------------------------------------------------------------------------- */

/* ---------------------------- Clinics ------------------------------------ */
IF OBJECT_ID(N'dbo.Clinics', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Clinics
    (
        ClinicID    INT             IDENTITY(1,1) NOT NULL,
        ClinicName  NVARCHAR(150)   NOT NULL,
        Address     NVARCHAR(255)   NULL,
        Phone       NVARCHAR(30)    NULL,
        LogoPath    NVARCHAR(500)   NULL,
        IsActive    BIT             NOT NULL CONSTRAINT DF_Clinics_IsActive DEFAULT (1),
        CONSTRAINT PK_Clinics PRIMARY KEY CLUSTERED (ClinicID),
        CONSTRAINT UQ_Clinics_ClinicName UNIQUE (ClinicName)
    );

    PRINT 'Table dbo.Clinics created.';
END
GO

/* ----------------------------- Users ------------------------------------- */
IF OBJECT_ID(N'dbo.Users', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Users
    (
        UserID          INT             IDENTITY(1,1) NOT NULL,
        ClinicID        INT             NULL,          -- NULL => SuperAdmin
        Username        NVARCHAR(50)    NOT NULL,
        PasswordHash    NVARCHAR(200)   NOT NULL,
        PasswordSalt    NVARCHAR(200)   NOT NULL,
        FullName        NVARCHAR(150)   NOT NULL,
        Role            NVARCHAR(20)    NOT NULL,
        IsActive        BIT             NOT NULL CONSTRAINT DF_Users_IsActive DEFAULT (1),
        FailedAttempts  INT             NOT NULL CONSTRAINT DF_Users_FailedAttempts DEFAULT (0),
        LockoutUntil    DATETIME2(0)    NULL,
        CreatedDate     DATETIME2(0)    NOT NULL CONSTRAINT DF_Users_CreatedDate DEFAULT (SYSDATETIME()),

        CONSTRAINT PK_Users PRIMARY KEY CLUSTERED (UserID),
        CONSTRAINT UQ_Users_Username UNIQUE (Username),
        CONSTRAINT FK_Users_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT CK_Users_Role CHECK (Role IN (N'SuperAdmin', N'Doctor', N'Receptionist')),
        CONSTRAINT CK_Users_FailedAttempts CHECK (FailedAttempts >= 0)
    );

    PRINT 'Table dbo.Users created.';
END
GO

/* ---------------------------- Patients ----------------------------------- */
IF OBJECT_ID(N'dbo.Patients', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Patients
    (
        PatientID        INT             IDENTITY(1,1) NOT NULL,
        ClinicID         INT             NOT NULL,
        FullName         NVARCHAR(150)   NOT NULL,
        DateOfBirth      DATE            NOT NULL,
        Gender           NVARCHAR(10)    NOT NULL,
        Phone            NVARCHAR(30)    NULL,
        Address          NVARCHAR(255)   NULL,
        HeightCm         DECIMAL(5,1)    NULL,
        WeightKg         DECIMAL(5,1)    NULL,
        ChronicDiseases  NVARCHAR(MAX)   NULL,
        Allergies        NVARCHAR(MAX)   NULL,
        Notes            NVARCHAR(MAX)   NULL,
        CreatedDate      DATETIME2(0)    NOT NULL CONSTRAINT DF_Patients_CreatedDate DEFAULT (SYSDATETIME()),
        IsDeleted        BIT             NOT NULL CONSTRAINT DF_Patients_IsDeleted DEFAULT (0),

        CONSTRAINT PK_Patients PRIMARY KEY CLUSTERED (PatientID),
        CONSTRAINT FK_Patients_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT CK_Patients_Gender CHECK (Gender IN (N'Male', N'Female')),
        CONSTRAINT CK_Patients_Height CHECK (HeightCm IS NULL OR HeightCm > 0),
        CONSTRAINT CK_Patients_Weight CHECK (WeightKg IS NULL OR WeightKg > 0),
        CONSTRAINT CK_Patients_DOB CHECK (DateOfBirth <= CAST(SYSDATETIME() AS DATE))
    );

    PRINT 'Table dbo.Patients created.';
END
GO

/* -------------------------- Appointments --------------------------------- */
IF OBJECT_ID(N'dbo.Appointments', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Appointments
    (
        AppointmentID    INT             IDENTITY(1,1) NOT NULL,
        ClinicID         INT             NOT NULL,
        PatientID        INT             NOT NULL,
        DoctorID         INT             NOT NULL,
        AppointmentDate  DATETIME2(0)    NOT NULL,
        VisitType        NVARCHAR(10)    NOT NULL CONSTRAINT DF_Appointments_VisitType DEFAULT (N'New'),
        ExamType         NVARCHAR(100)   NULL,
        Status           NVARCHAR(20)    NOT NULL CONSTRAINT DF_Appointments_Status DEFAULT (N'Booked'),
        Notes            NVARCHAR(MAX)   NULL,

        CONSTRAINT PK_Appointments PRIMARY KEY CLUSTERED (AppointmentID),
        CONSTRAINT FK_Appointments_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT FK_Appointments_Patients FOREIGN KEY (PatientID)
            REFERENCES dbo.Patients (PatientID),
        CONSTRAINT FK_Appointments_Users FOREIGN KEY (DoctorID)
            REFERENCES dbo.Users (UserID),
        CONSTRAINT CK_Appointments_VisitType CHECK (VisitType IN (N'New', N'FollowUp')),
        CONSTRAINT CK_Appointments_Status CHECK (Status IN (N'Booked', N'CheckedIn', N'Completed', N'Cancelled', N'NoShow'))
    );

    PRINT 'Table dbo.Appointments created.';
END
GO

/* -------------------------- Prescriptions -------------------------------- */
IF OBJECT_ID(N'dbo.Prescriptions', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Prescriptions
    (
        PrescriptionID  INT             IDENTITY(1,1) NOT NULL,
        ClinicID        INT             NOT NULL,
        PatientID       INT             NOT NULL,
        DoctorID        INT             NOT NULL,
        AppointmentID   INT             NULL,
        Diagnosis       NVARCHAR(MAX)   NULL,
        Notes           NVARCHAR(MAX)   NULL,
        CreatedDate     DATETIME2(0)    NOT NULL CONSTRAINT DF_Prescriptions_CreatedDate DEFAULT (SYSDATETIME()),

        CONSTRAINT PK_Prescriptions PRIMARY KEY CLUSTERED (PrescriptionID),
        CONSTRAINT FK_Prescriptions_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT FK_Prescriptions_Patients FOREIGN KEY (PatientID)
            REFERENCES dbo.Patients (PatientID),
        CONSTRAINT FK_Prescriptions_Users FOREIGN KEY (DoctorID)
            REFERENCES dbo.Users (UserID),
        CONSTRAINT FK_Prescriptions_Appointments FOREIGN KEY (AppointmentID)
            REFERENCES dbo.Appointments (AppointmentID)
    );

    PRINT 'Table dbo.Prescriptions created.';
END
GO

/* ------------------------ PrescriptionItems ------------------------------ */
IF OBJECT_ID(N'dbo.PrescriptionItems', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PrescriptionItems
    (
        ItemID        INT             IDENTITY(1,1) NOT NULL,
        PrescriptionID INT            NOT NULL,
        MedicineName  NVARCHAR(150)   NOT NULL,
        Dose          NVARCHAR(50)    NULL,
        Frequency     NVARCHAR(50)    NULL,
        Duration      NVARCHAR(50)    NULL,
        Instructions  NVARCHAR(255)   NULL,

        CONSTRAINT PK_PrescriptionItems PRIMARY KEY CLUSTERED (ItemID),
        CONSTRAINT FK_PrescriptionItems_Prescriptions FOREIGN KEY (PrescriptionID)
            REFERENCES dbo.Prescriptions (PrescriptionID)
    );

    PRINT 'Table dbo.PrescriptionItems created.';
END
GO

/* --------------------------- PatientFiles -------------------------------- */
IF OBJECT_ID(N'dbo.PatientFiles', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.PatientFiles
    (
        FileID       INT             IDENTITY(1,1) NOT NULL,
        ClinicID     INT             NOT NULL,
        PatientID    INT             NOT NULL,
        FileName     NVARCHAR(255)   NOT NULL,
        FileType     NVARCHAR(50)    NULL,
        FileData     VARBINARY(MAX)  NULL,      -- files are stored inside the database
        Description  NVARCHAR(255)   NULL,
        UploadDate   DATETIME2(0)    NOT NULL CONSTRAINT DF_PatientFiles_UploadDate DEFAULT (SYSDATETIME()),
        UploadedBy   INT             NULL,

        CONSTRAINT PK_PatientFiles PRIMARY KEY CLUSTERED (FileID),
        CONSTRAINT FK_PatientFiles_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT FK_PatientFiles_Patients FOREIGN KEY (PatientID)
            REFERENCES dbo.Patients (PatientID),
        CONSTRAINT FK_PatientFiles_Users FOREIGN KEY (UploadedBy)
            REFERENCES dbo.Users (UserID)
    );

    PRINT 'Table dbo.PatientFiles created.';
END
GO

/* ----------------------------- Invoices ---------------------------------- */
IF OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Invoices
    (
        InvoiceID         INT             IDENTITY(1,1) NOT NULL,
        ClinicID          INT             NOT NULL,
        PatientID         INT             NOT NULL,
        AppointmentID     INT             NULL,
        QueueDate         DATE            NOT NULL,
        DailyQueueNumber  INT             NOT NULL,
        ExamFee           DECIMAL(18,2)   NOT NULL CONSTRAINT DF_Invoices_ExamFee DEFAULT (0),
        Discount          DECIMAL(18,2)   NOT NULL CONSTRAINT DF_Invoices_Discount DEFAULT (0),
        /* TotalAmount and Remaining are computed => always consistent with the fee. */
        TotalAmount       AS (ExamFee - Discount) PERSISTED,
        AmountPaid        DECIMAL(18,2)   NOT NULL CONSTRAINT DF_Invoices_AmountPaid DEFAULT (0),
        Remaining         AS (ExamFee - Discount - AmountPaid) PERSISTED,
        PaymentStatus     NVARCHAR(20)    NOT NULL CONSTRAINT DF_Invoices_PaymentStatus DEFAULT (N'Unpaid'),
        PaymentMethod     NVARCHAR(20)    NOT NULL CONSTRAINT DF_Invoices_PaymentMethod DEFAULT (N'Cash'),
        InvoiceDate       DATETIME2(0)    NOT NULL CONSTRAINT DF_Invoices_InvoiceDate DEFAULT (SYSDATETIME()),
        CreatedBy         INT             NOT NULL,
        CancelReason      NVARCHAR(255)   NULL,

        CONSTRAINT PK_Invoices PRIMARY KEY CLUSTERED (InvoiceID),
        CONSTRAINT UQ_Invoices_Clinic_QueueDate_Number UNIQUE (ClinicID, QueueDate, DailyQueueNumber),
        CONSTRAINT FK_Invoices_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT FK_Invoices_Patients FOREIGN KEY (PatientID)
            REFERENCES dbo.Patients (PatientID),
        CONSTRAINT FK_Invoices_Appointments FOREIGN KEY (AppointmentID)
            REFERENCES dbo.Appointments (AppointmentID),
        CONSTRAINT FK_Invoices_Users FOREIGN KEY (CreatedBy)
            REFERENCES dbo.Users (UserID),
        CONSTRAINT CK_Invoices_PaymentStatus CHECK (PaymentStatus IN (N'Paid', N'Partial', N'Unpaid', N'Cancelled')),
        CONSTRAINT CK_Invoices_PaymentMethod CHECK (PaymentMethod IN (N'Cash', N'Card', N'Wallet', N'Transfer')),
        CONSTRAINT CK_Invoices_ExamFee CHECK (ExamFee >= 0),
        CONSTRAINT CK_Invoices_Discount CHECK (Discount >= 0 AND Discount <= ExamFee),
        CONSTRAINT CK_Invoices_AmountPaid CHECK (AmountPaid >= 0),
        CONSTRAINT CK_Invoices_QueueNumber CHECK (DailyQueueNumber > 0)
    );

    PRINT 'Table dbo.Invoices created.';
END
GO

/* ----------------------------- Expenses ---------------------------------- */
IF OBJECT_ID(N'dbo.Expenses', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.Expenses
    (
        ExpenseID    INT             IDENTITY(1,1) NOT NULL,
        ClinicID     INT             NOT NULL,
        ItemName     NVARCHAR(150)   NOT NULL,
        ExpenseDate  DATE            NOT NULL,
        Amount       DECIMAL(18,2)   NOT NULL,
        Description  NVARCHAR(255)   NULL,
        CreatedBy    INT             NOT NULL,

        CONSTRAINT PK_Expenses PRIMARY KEY CLUSTERED (ExpenseID),
        CONSTRAINT FK_Expenses_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT FK_Expenses_Users FOREIGN KEY (CreatedBy)
            REFERENCES dbo.Users (UserID),
        CONSTRAINT CK_Expenses_Amount CHECK (Amount > 0)
    );

    PRINT 'Table dbo.Expenses created.';
END
GO

/* ------------------------- EgyptianMedicines ----------------------------- */
IF OBJECT_ID(N'dbo.EgyptianMedicines', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.EgyptianMedicines
    (
        MedicineID        INT             IDENTITY(1,1) NOT NULL,
        TradeNameEn       NVARCHAR(150)   NOT NULL,
        TradeNameAr       NVARCHAR(150)   NOT NULL,
        ActiveIngredient  NVARCHAR(200)   NULL,
        Form              NVARCHAR(50)    NULL,
        Strength          NVARCHAR(50)    NULL,

        CONSTRAINT PK_EgyptianMedicines PRIMARY KEY CLUSTERED (MedicineID)
    );

    PRINT 'Table dbo.EgyptianMedicines created.';
END
GO

/* -------------------------- DailyQueueCounter ---------------------------- */
IF OBJECT_ID(N'dbo.DailyQueueCounter', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.DailyQueueCounter
    (
        ClinicID    INT             NOT NULL,
        QueueDate   DATE            NOT NULL,
        LastNumber  INT             NOT NULL CONSTRAINT DF_DailyQueueCounter_LastNumber DEFAULT (0),

        CONSTRAINT PK_DailyQueueCounter PRIMARY KEY CLUSTERED (ClinicID, QueueDate),
        CONSTRAINT FK_DailyQueueCounter_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT CK_DailyQueueCounter_LastNumber CHECK (LastNumber >= 0)
    );

    PRINT 'Table dbo.DailyQueueCounter created.';
END
GO

/* ----------------------------- AuditLog ---------------------------------- */
IF OBJECT_ID(N'dbo.AuditLog', N'U') IS NULL
BEGIN
    CREATE TABLE dbo.AuditLog
    (
        LogID      BIGINT          IDENTITY(1,1) NOT NULL,
        ClinicID   INT             NULL,
        UserID     INT             NULL,
        Action     NVARCHAR(50)    NOT NULL,
        TableName  NVARCHAR(100)   NULL,
        RecordID   INT             NULL,
        Details    NVARCHAR(MAX)   NULL,
        LogDate    DATETIME2(0)    NOT NULL CONSTRAINT DF_AuditLog_LogDate DEFAULT (SYSDATETIME()),

        CONSTRAINT PK_AuditLog PRIMARY KEY CLUSTERED (LogID),
        CONSTRAINT FK_AuditLog_Clinics FOREIGN KEY (ClinicID)
            REFERENCES dbo.Clinics (ClinicID),
        CONSTRAINT FK_AuditLog_Users FOREIGN KEY (UserID)
            REFERENCES dbo.Users (UserID)
    );

    PRINT 'Table dbo.AuditLog created.';
END
GO

/* ---------------------------------------------------------------------------
   3) INDEXES  (idempotent)
   --------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Clinics_Phone' AND object_id = OBJECT_ID(N'dbo.Clinics'))
    CREATE INDEX IX_Clinics_Phone ON dbo.Clinics (Phone);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_ClinicID' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX IX_Users_ClinicID ON dbo.Users (ClinicID);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Users_Role' AND object_id = OBJECT_ID(N'dbo.Users'))
    CREATE INDEX IX_Users_Role ON dbo.Users (Role);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Patients_ClinicID' AND object_id = OBJECT_ID(N'dbo.Patients'))
    CREATE INDEX IX_Patients_ClinicID ON dbo.Patients (ClinicID, IsDeleted);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Patients_Phone' AND object_id = OBJECT_ID(N'dbo.Patients'))
    CREATE INDEX IX_Patients_Phone ON dbo.Patients (Phone);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Patients_FullName' AND object_id = OBJECT_ID(N'dbo.Patients'))
    CREATE INDEX IX_Patients_FullName ON dbo.Patients (FullName);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Patients_ClinicID_CreatedDate' AND object_id = OBJECT_ID(N'dbo.Patients'))
    CREATE INDEX IX_Patients_ClinicID_CreatedDate ON dbo.Patients (ClinicID, CreatedDate);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Appointments_ClinicID_AppointmentDate' AND object_id = OBJECT_ID(N'dbo.Appointments'))
    CREATE INDEX IX_Appointments_ClinicID_AppointmentDate ON dbo.Appointments (ClinicID, AppointmentDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Appointments_PatientID' AND object_id = OBJECT_ID(N'dbo.Appointments'))
    CREATE INDEX IX_Appointments_PatientID ON dbo.Appointments (PatientID, AppointmentDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Appointments_DoctorID' AND object_id = OBJECT_ID(N'dbo.Appointments'))
    CREATE INDEX IX_Appointments_DoctorID ON dbo.Appointments (DoctorID, AppointmentDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Appointments_Status' AND object_id = OBJECT_ID(N'dbo.Appointments'))
    CREATE INDEX IX_Appointments_Status ON dbo.Appointments (ClinicID, Status);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Prescriptions_ClinicID' AND object_id = OBJECT_ID(N'dbo.Prescriptions'))
    CREATE INDEX IX_Prescriptions_ClinicID ON dbo.Prescriptions (ClinicID, CreatedDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Prescriptions_PatientID' AND object_id = OBJECT_ID(N'dbo.Prescriptions'))
    CREATE INDEX IX_Prescriptions_PatientID ON dbo.Prescriptions (PatientID, CreatedDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Prescriptions_DoctorID' AND object_id = OBJECT_ID(N'dbo.Prescriptions'))
    CREATE INDEX IX_Prescriptions_DoctorID ON dbo.Prescriptions (DoctorID);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PrescriptionItems_PrescriptionID' AND object_id = OBJECT_ID(N'dbo.PrescriptionItems'))
    CREATE INDEX IX_PrescriptionItems_PrescriptionID ON dbo.PrescriptionItems (PrescriptionID);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PatientFiles_ClinicID' AND object_id = OBJECT_ID(N'dbo.PatientFiles'))
    CREATE INDEX IX_PatientFiles_ClinicID ON dbo.PatientFiles (ClinicID, UploadDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_PatientFiles_PatientID' AND object_id = OBJECT_ID(N'dbo.PatientFiles'))
    CREATE INDEX IX_PatientFiles_PatientID ON dbo.PatientFiles (PatientID, UploadDate);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Invoices_ClinicID_QueueDate' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    CREATE INDEX IX_Invoices_ClinicID_QueueDate ON dbo.Invoices (ClinicID, QueueDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Invoices_PatientID' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    CREATE INDEX IX_Invoices_PatientID ON dbo.Invoices (PatientID, InvoiceDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Invoices_InvoiceDate' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    CREATE INDEX IX_Invoices_InvoiceDate ON dbo.Invoices (InvoiceDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Invoices_PaymentStatus' AND object_id = OBJECT_ID(N'dbo.Invoices'))
    CREATE INDEX IX_Invoices_PaymentStatus ON dbo.Invoices (ClinicID, PaymentStatus);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_Expenses_ClinicID_ExpenseDate' AND object_id = OBJECT_ID(N'dbo.Expenses'))
    CREATE INDEX IX_Expenses_ClinicID_ExpenseDate ON dbo.Expenses (ClinicID, ExpenseDate);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EgyptianMedicines_TradeNameEn' AND object_id = OBJECT_ID(N'dbo.EgyptianMedicines'))
    CREATE INDEX IX_EgyptianMedicines_TradeNameEn ON dbo.EgyptianMedicines (TradeNameEn);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EgyptianMedicines_TradeNameAr' AND object_id = OBJECT_ID(N'dbo.EgyptianMedicines'))
    CREATE INDEX IX_EgyptianMedicines_TradeNameAr ON dbo.EgyptianMedicines (TradeNameAr);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_EgyptianMedicines_ActiveIngredient' AND object_id = OBJECT_ID(N'dbo.EgyptianMedicines'))
    CREATE INDEX IX_EgyptianMedicines_ActiveIngredient ON dbo.EgyptianMedicines (ActiveIngredient);
GO

IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLog_ClinicID_LogDate' AND object_id = OBJECT_ID(N'dbo.AuditLog'))
    CREATE INDEX IX_AuditLog_ClinicID_LogDate ON dbo.AuditLog (ClinicID, LogDate);
GO
IF NOT EXISTS (SELECT 1 FROM sys.indexes WHERE name = N'IX_AuditLog_UserID' AND object_id = OBJECT_ID(N'dbo.AuditLog'))
    CREATE INDEX IX_AuditLog_UserID ON dbo.AuditLog (UserID, LogDate);
GO

/* ---------------------------------------------------------------------------
   4) STORED PROCEDURES
   --------------------------------------------------------------------------- */

/* ---------------------------------------------------------------------------
   usp_CreateInvoice
   Creates an invoice and generates a concurrency-safe daily queue number.
   The MERGE ... WITH (HOLDLOCK) upsert + the surrounding transaction guarantee
   that two simultaneous callers can never receive the same number.
   Returns a single row: InvoiceID, DailyQueueNumber (also via OUTPUT params).
   --------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.usp_CreateInvoice
    @ClinicID         INT,
    @PatientID        INT,
    @ExamFee          DECIMAL(18,2),
    @CreatedBy        INT,
    @AppointmentID    INT           = NULL,
    @QueueDate        DATE          = NULL,
    @Discount         DECIMAL(18,2) = 0,
    @AmountPaid       DECIMAL(18,2) = 0,
    @PaymentMethod    NVARCHAR(20)  = N'Cash',
    @InvoiceID        INT           = NULL OUTPUT,
    @DailyQueueNumber INT           = NULL OUTPUT
AS
BEGIN
    SET NOCOUNT ON;
    SET XACT_ABORT ON;

    /* -------- basic validation -------- */
    IF @QueueDate IS NULL
        SET @QueueDate = CAST(SYSDATETIME() AS DATE);

    IF @ExamFee IS NULL OR @ExamFee < 0
    BEGIN
        RAISERROR(N'ExamFee must be a non-negative value.', 16, 1);
        RETURN;
    END

    IF @Discount IS NULL OR @Discount < 0 OR @Discount > @ExamFee
    BEGIN
        RAISERROR(N'Discount must be between 0 and ExamFee.', 16, 1);
        RETURN;
    END

    IF @AmountPaid IS NULL OR @AmountPaid < 0
    BEGIN
        RAISERROR(N'AmountPaid must be a non-negative value.', 16, 1);
        RETURN;
    END

    IF @PaymentMethod NOT IN (N'Cash', N'Card', N'Wallet', N'Transfer')
        SET @PaymentMethod = N'Cash';

    IF NOT EXISTS (SELECT 1 FROM dbo.Clinics WHERE ClinicID = @ClinicID)
    BEGIN
        RAISERROR(N'Clinic does not exist.', 16, 1);
        RETURN;
    END

    IF NOT EXISTS (SELECT 1 FROM dbo.Patients WHERE PatientID = @PatientID AND ClinicID = @ClinicID AND IsDeleted = 0)
    BEGIN
        RAISERROR(N'Patient does not exist in this clinic.', 16, 1);
        RETURN;
    END

    IF @AppointmentID IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.Appointments WHERE AppointmentID = @AppointmentID AND ClinicID = @ClinicID)
    BEGIN
        RAISERROR(N'Appointment does not exist in this clinic.', 16, 1);
        RETURN;
    END

    /* Payment status is derived from the amounts. */
    DECLARE @Total    DECIMAL(18,2) = @ExamFee - @Discount;
    DECLARE @Status   NVARCHAR(20)  =
        CASE WHEN @AmountPaid >= @Total THEN N'Paid'
             WHEN @AmountPaid <= 0      THEN N'Unpaid'
             ELSE N'Partial' END;

    DECLARE @Attempt INT = 0;
    DECLARE @MaxAttempts INT = 3;

    WHILE @Attempt < @MaxAttempts
    BEGIN
        BEGIN TRY
            BEGIN TRANSACTION;

            /* Atomic "get or create + increment" of the daily counter.
               HOLDLOCK keeps a range lock on the (ClinicID, QueueDate) key so a
               concurrent session waits here instead of inserting a duplicate. */
            MERGE dbo.DailyQueueCounter WITH (HOLDLOCK) AS target
            USING (SELECT @ClinicID AS ClinicID, @QueueDate AS QueueDate) AS source
                ON  target.ClinicID  = source.ClinicID
                AND target.QueueDate = source.QueueDate
            WHEN MATCHED THEN
                UPDATE SET LastNumber = target.LastNumber + 1
            WHEN NOT MATCHED THEN
                INSERT (ClinicID, QueueDate, LastNumber)
                VALUES (source.ClinicID, source.QueueDate, 1);

            /* Read back the number we just reserved (row is locked in this tran). */
            SELECT @DailyQueueNumber = LastNumber
            FROM dbo.DailyQueueCounter WITH (UPDLOCK, HOLDLOCK)
            WHERE ClinicID = @ClinicID AND QueueDate = @QueueDate;

            INSERT INTO dbo.Invoices
            (
                ClinicID, PatientID, AppointmentID, QueueDate, DailyQueueNumber,
                ExamFee, Discount, AmountPaid, PaymentStatus, PaymentMethod,
                InvoiceDate, CreatedBy
            )
            VALUES
            (
                @ClinicID, @PatientID, @AppointmentID, @QueueDate, @DailyQueueNumber,
                @ExamFee, @Discount, @AmountPaid, @Status, @PaymentMethod,
                SYSDATETIME(), @CreatedBy
            );

            SET @InvoiceID = CAST(SCOPE_IDENTITY() AS INT);

            COMMIT TRANSACTION;
            BREAK;
        END TRY
        BEGIN CATCH
            IF @@TRANCOUNT > 0
                ROLLBACK TRANSACTION;

            /* 1205 = deadlock victim, 2627/2601 = duplicate key (counter race). */
            IF ERROR_NUMBER() IN (1205, 2627, 2601) AND @Attempt + 1 < @MaxAttempts
            BEGIN
                SET @Attempt = @Attempt + 1;
                SET @InvoiceID = NULL;
                SET @DailyQueueNumber = NULL;
                WAITFOR DELAY '00:00:00.100';
                CONTINUE;
            END

            ;THROW;
        END CATCH
    END

    SELECT @InvoiceID AS InvoiceID, @DailyQueueNumber AS DailyQueueNumber;
END
GO

/* ---------------------------------------------------------------------------
   usp_Dashboard
   Returns one row with the clinic's daily KPIs.
   --------------------------------------------------------------------------- */
CREATE OR ALTER PROCEDURE dbo.usp_Dashboard
    @ClinicID INT
AS
BEGIN
    SET NOCOUNT ON;

    DECLARE @Today DATE = CAST(SYSDATETIME() AS DATE);

    SELECT
        /* Distinct patients who have an active appointment today */
        (SELECT COUNT(DISTINCT a.PatientID)
           FROM dbo.Appointments a
          WHERE a.ClinicID = @ClinicID
            AND CAST(a.AppointmentDate AS DATE) = @Today
            AND a.Status <> N'Cancelled')                                    AS TodayPatients,

        /* Money actually collected today (cancelled invoices excluded) */
        (SELECT ISNULL(SUM(i.AmountPaid), 0)
           FROM dbo.Invoices i
          WHERE i.ClinicID = @ClinicID
            AND i.QueueDate = @Today
            AND i.PaymentStatus <> N'Cancelled')                             AS TodayRevenue,

        /* Appointments still waiting to be seen (today and later) */
        (SELECT COUNT(*)
           FROM dbo.Appointments a
          WHERE a.ClinicID = @ClinicID
            AND a.Status IN (N'Booked', N'CheckedIn')
            AND CAST(a.AppointmentDate AS DATE) >= @Today)                   AS PendingAppointments,

        /* Invoices issued today */
        (SELECT COUNT(*)
           FROM dbo.Invoices i
          WHERE i.ClinicID = @ClinicID
            AND i.QueueDate = @Today
            AND i.PaymentStatus <> N'Cancelled')                             AS TodayInvoices,

        /* Total unpaid balance for this clinic */
        (SELECT ISNULL(SUM(i.Remaining), 0)
           FROM dbo.Invoices i
          WHERE i.ClinicID = @ClinicID
            AND i.PaymentStatus IN (N'Unpaid', N'Partial'))                  AS OutstandingAmount;
END
GO

/* ---------------------------------------------------------------------------
   5) SEED DATA
   --------------------------------------------------------------------------- */

/* ------------------------- Sample clinic --------------------------------- */
IF NOT EXISTS (SELECT 1 FROM dbo.Clinics WHERE ClinicName = N'عيادة النور التخصصية')
BEGIN
    INSERT INTO dbo.Clinics (ClinicName, Address, Phone, LogoPath, IsActive)
    VALUES (N'عيادة النور التخصصية', N'١٢ شارع الجمهورية، القاهرة', N'01000000000', NULL, 1);

    PRINT 'Sample clinic inserted.';
END
GO

/* ------------------------- SuperAdmin user -------------------------------
   The SuperAdmin has ClinicID = NULL.
   IMPORTANT: PasswordHash / PasswordSalt are PLACEHOLDERS. They must be
   replaced by the application (PBKDF2, Rfc2898DeriveBytes SHA256, 100000+
   iterations, random salt) on first run / first login setup. Until then the
   account cannot log in, which is intentional and safe.
   ------------------------------------------------------------------------- */
IF NOT EXISTS (SELECT 1 FROM dbo.Users WHERE Username = N'superadmin')
BEGIN
    INSERT INTO dbo.Users (ClinicID, Username, PasswordHash, PasswordSalt, FullName, Role, IsActive, FailedAttempts, LockoutUntil, CreatedDate)
    VALUES (NULL, N'superadmin', N'PLACEHOLDER_HASH_SET_FROM_APP', N'PLACEHOLDER_SALT_SET_FROM_APP',
            N'مدير النظام', N'SuperAdmin', 1, 0, NULL, SYSDATETIME());

    PRINT 'SuperAdmin placeholder user inserted.';
END
GO

/* --------------------- Egyptian medicines catalogue ----------------------
   ~168 real medicines commonly sold in Egyptian pharmacies.
   The staging temp table is compared with the target table so the seed is
   idempotent (re-running the script never duplicates rows).
   ------------------------------------------------------------------------- */
IF OBJECT_ID(N'tempdb..#Meds') IS NOT NULL
    DROP TABLE #Meds;

CREATE TABLE #Meds
(
    TradeNameEn      NVARCHAR(150) COLLATE DATABASE_DEFAULT NOT NULL,
    TradeNameAr      NVARCHAR(150) COLLATE DATABASE_DEFAULT NOT NULL,
    ActiveIngredient NVARCHAR(200) COLLATE DATABASE_DEFAULT NULL,
    Form             NVARCHAR(50)  COLLATE DATABASE_DEFAULT NULL,
    Strength         NVARCHAR(50)  COLLATE DATABASE_DEFAULT NULL
);

/* --- Batch 1: analgesics / antipyretics --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Panadol',              N'بانادول',              N'Paracetamol',                                        N'Tablet',    N'500 mg'),
(N'Panadol Extra',        N'بانادول إكسترا',       N'Paracetamol + Caffeine',                             N'Tablet',    N'500 mg + 65 mg'),
(N'Panadol Cold & Flu',   N'بانادول كولد آند فلو', N'Paracetamol + Pseudoephedrine + Chlorpheniramine',   N'Tablet',    N'500/30/2 mg'),
(N'Panadol Joint',        N'بانادول جوينت',        N'Paracetamol (Extended Release)',                     N'Tablet',    N'665 mg'),
(N'Adol',                 N'أدول',                 N'Paracetamol',                                        N'Tablet',    N'500 mg'),
(N'Adol Extra',           N'أدول إكسترا',          N'Paracetamol + Caffeine',                             N'Tablet',    N'500 mg + 65 mg'),
(N'Adol Cold & Flu',      N'أدول كولد آند فلو',    N'Paracetamol + Pseudoephedrine + Chlorpheniramine',   N'Tablet',    N'500/30/2 mg'),
(N'Cetal',                N'سيتال',                N'Paracetamol',                                        N'Syrup',     N'120 mg/5 ml'),
(N'Paramol',              N'بارامول',              N'Paracetamol',                                        N'Tablet',    N'500 mg'),
(N'Solpadeine',           N'سولبادين',             N'Paracetamol + Codeine + Caffeine',                   N'Capsule',   N'500/8/30 mg'),
(N'Congestal',            N'كونجستال',             N'Paracetamol + Pseudoephedrine + Chlorpheniramine',   N'Tablet',    N'500/30/2 mg'),
(N'Comtrex',              N'كومتريكس',             N'Paracetamol + Dextromethorphan + Pseudoephedrine',   N'Syrup',     N'120 ml'),
(N'Aspocid',              N'أسبرسيد',              N'Acetylsalicylic Acid (Aspirin)',                     N'Tablet',    N'75 mg'),
(N'Aspirin Protect',      N'أسبرين بروتكت',        N'Acetylsalicylic Acid (Aspirin)',                     N'Tablet',    N'100 mg');

/* --- Batch 2: NSAIDs --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Cataflam',             N'كتافلام',              N'Diclofenac Potassium',                               N'Tablet',    N'50 mg'),
(N'Voltaren',             N'فولتارين',             N'Diclofenac Sodium',                                  N'Tablet',    N'50 mg'),
(N'Voltaren Emulgel',     N'فولتارين إمولجيل',     N'Diclofenac Diethylamine',                            N'Gel',       N'1%'),
(N'Voltaren Injection',   N'فولتارين حقن',         N'Diclofenac Sodium',                                  N'Ampoule',   N'75 mg/3 ml'),
(N'Brufen',               N'بروفين',               N'Ibuprofen',                                          N'Tablet',    N'400 mg'),
(N'Brufen 600',           N'بروفين 600',           N'Ibuprofen',                                          N'Tablet',    N'600 mg'),
(N'Brufen Syrup',         N'بروفين شراب',          N'Ibuprofen',                                          N'Suspension',N'100 mg/5 ml'),
(N'Diclac',               N'ديكلاك',               N'Diclofenac Sodium',                                  N'Tablet',    N'50 mg'),
(N'Mobile',               N'موبيل',                N'Piroxicam',                                          N'Tablet',    N'20 mg'),
(N'Feldene',              N'فيلدين',               N'Piroxicam',                                          N'Capsule',   N'20 mg'),
(N'Celebrex',             N'سيليبريكس',            N'Celecoxib',                                          N'Capsule',   N'200 mg'),
(N'Arcoxia',              N'أركوكسيا',             N'Etoricoxib',                                         N'Tablet',    N'90 mg'),
(N'Naprosyn',             N'نابروسين',             N'Naproxen',                                           N'Tablet',    N'500 mg'),
(N'Indocid',              N'إندوسيد',              N'Indomethacin',                                       N'Capsule',   N'25 mg');

/* --- Batch 3: antibiotics / anti-infectives --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Augmentin',            N'أوجمنتين',             N'Amoxicillin + Clavulanic Acid',                      N'Tablet',    N'1 g'),
(N'Augmentin 625',        N'أوجمنتين 625',         N'Amoxicillin + Clavulanic Acid',                      N'Tablet',    N'500 mg + 125 mg'),
(N'Augmentin IV',         N'أوجمنتين حقن',         N'Amoxicillin + Clavulanic Acid',                      N'Vial',      N'1.2 g'),
(N'Hibiotic',             N'هيبيوتك',              N'Amoxicillin + Clavulanic Acid',                      N'Tablet',    N'500 mg + 125 mg'),
(N'Curam',                N'كورام',                N'Amoxicillin + Clavulanic Acid',                      N'Tablet',    N'625 mg'),
(N'E-Mox',                N'إي-موكس',              N'Amoxicillin',                                        N'Capsule',   N'500 mg'),
(N'Amoxil',               N'أموكسيل',              N'Amoxicillin',                                        N'Capsule',   N'500 mg'),
(N'Zithromax',            N'زيثروماكس',            N'Azithromycin',                                       N'Tablet',    N'500 mg'),
(N'Zithromax Suspension', N'زيثروماكس شراب',       N'Azithromycin',                                       N'Suspension',N'200 mg/5 ml'),
(N'Azrolid',              N'أزروليد',              N'Azithromycin',                                       N'Suspension',N'200 mg/5 ml'),
(N'Cipro',                N'سيبرو',                N'Ciprofloxacin',                                      N'Tablet',    N'500 mg'),
(N'Tavanic',              N'تافانيك',              N'Levofloxacin',                                       N'Tablet',    N'500 mg'),
(N'Flagyl',               N'فلاجيل',               N'Metronidazole',                                      N'Tablet',    N'500 mg'),
(N'Antinal',              N'أنتينال',              N'Nifuroxazide',                                       N'Capsule',   N'200 mg'),
(N'Antinal Suspension',   N'أنتينال شراب',         N'Nifuroxazide',                                       N'Suspension',N'220 mg/5 ml');

/* --- Batch 4: antibiotics (continued) --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Klaricid',             N'كلاريسيد',             N'Clarithromycin',                                     N'Tablet',    N'500 mg'),
(N'Dalacin C',            N'دالاسين سي',           N'Clindamycin',                                        N'Capsule',   N'300 mg'),
(N'Vibramycin',           N'فيبراميسين',           N'Doxycycline',                                        N'Capsule',   N'100 mg'),
(N'Rovamycin',            N'روفاميسين',            N'Spiramycin',                                         N'Tablet',    N'1.5 MIU'),
(N'Rocephin',             N'روشيفين',              N'Ceftriaxone',                                        N'Vial',      N'1 g'),
(N'Unasyn',               N'يوناسين',              N'Ampicillin + Sulbactam',                             N'Vial',      N'1.5 g'),
(N'Fortum',               N'فورتوم',               N'Ceftazidime',                                        N'Vial',      N'1 g'),
(N'Targocid',             N'تارجوسيد',             N'Teicoplanin',                                        N'Vial',      N'400 mg'),
(N'Uvamin',               N'يوفامين',              N'Nitrofurantoin',                                     N'Capsule',   N'100 mg'),
(N'Zinnat',               N'زينات',                N'Cefuroxime Axetil',                                  N'Tablet',    N'500 mg'),
(N'Cefotax',              N'سيفوتاكس',             N'Cefotaxime',                                         N'Vial',      N'1 g'),
(N'Septrin',              N'سيبتريم',              N'Sulfamethoxazole + Trimethoprim',                    N'Tablet',    N'400 mg + 80 mg');

/* --- Batch 5: cardiovascular --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Concor',               N'كونكور',               N'Bisoprolol Fumarate',                                N'Tablet',    N'5 mg'),
(N'Concor 10',            N'كونكور 10',            N'Bisoprolol Fumarate',                                N'Tablet',    N'10 mg'),
(N'Concor Plus',          N'كونكور بلس',           N'Bisoprolol + Hydrochlorothiazide',                   N'Tablet',    N'5 mg + 12.5 mg'),
(N'Norvasc',              N'نورفاسك',              N'Amlodipine Besylate',                                N'Tablet',    N'5 mg'),
(N'Capoten',              N'كابوتين',              N'Captopril',                                          N'Tablet',    N'25 mg'),
(N'Zestril',              N'زيستريل',              N'Lisinopril',                                         N'Tablet',    N'10 mg'),
(N'Tritace',              N'تريتاس',               N'Ramipril',                                           N'Tablet',    N'5 mg'),
(N'Cozaar',               N'كوزار',                N'Losartan Potassium',                                 N'Tablet',    N'50 mg'),
(N'Diovan',               N'ديوفان',               N'Valsartan',                                          N'Tablet',    N'80 mg'),
(N'Coversyl',             N'كوفرسيل',              N'Perindopril Arginine',                               N'Tablet',    N'5 mg'),
(N'Aldactone',            N'ألدكتون',              N'Spironolactone',                                     N'Tablet',    N'25 mg'),
(N'Lasix',                N'لازيكس',               N'Furosemide',                                         N'Tablet',    N'40 mg'),
(N'Lasix Ampoule',        N'لازيكس أمبول',         N'Furosemide',                                         N'Ampoule',   N'20 mg/2 ml'),
(N'Cordarone',            N'كوردارون',             N'Amiodarone',                                         N'Tablet',    N'200 mg'),
(N'Digoxin',              N'ديجوكسين',             N'Digoxin',                                            N'Tablet',    N'0.25 mg'),
(N'Plavix',               N'بلافيكس',              N'Clopidogrel',                                        N'Tablet',    N'75 mg'),
(N'Lipitor',              N'ليبيتور',              N'Atorvastatin',                                       N'Tablet',    N'20 mg'),
(N'Crestor',              N'كريستور',              N'Rosuvastatin',                                       N'Tablet',    N'10 mg'),
(N'Zocor',                N'زوكور',                N'Simvastatin',                                        N'Tablet',    N'20 mg');

/* --- Batch 6: diabetes / endocrine / acid-related --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Glucophage',           N'جلوكوفاج',             N'Metformin Hydrochloride',                            N'Tablet',    N'500 mg'),
(N'Glucophage 1000',      N'جلوكوفاج 1000',        N'Metformin Hydrochloride',                            N'Tablet',    N'1000 mg'),
(N'Cidophage',            N'سيدوفاج',              N'Metformin Hydrochloride',                            N'Tablet',    N'850 mg'),
(N'Amaryl',               N'أماريل',               N'Glimepiride',                                        N'Tablet',    N'2 mg'),
(N'Diamicron',            N'دياميكرون',            N'Gliclazide',                                         N'Tablet',    N'60 mg'),
(N'Januvia',              N'جانوفيا',              N'Sitagliptin',                                        N'Tablet',    N'100 mg'),
(N'Galvus',               N'جالفوس',               N'Vildagliptin',                                       N'Tablet',    N'50 mg'),
(N'Lantus',               N'لانتوس',               N'Insulin Glargine',                                   N'Injection', N'100 IU/ml'),
(N'Mixtard 30',           N'ميكستارد 30',          N'Insulin Human (30/70)',                              N'Injection', N'100 IU/ml'),
(N'Euthyrox 50',          N'إيوثيروكس 50',         N'Levothyroxine Sodium',                               N'Tablet',    N'50 mcg'),
(N'Euthyrox 100',         N'إيوثيروكس 100',        N'Levothyroxine Sodium',                               N'Tablet',    N'100 mcg'),
(N'Nexium',               N'نيكسيوم',              N'Esomeprazole Magnesium',                             N'Tablet',    N'40 mg'),
(N'Nexium 20',            N'نيكسيوم 20',           N'Esomeprazole Magnesium',                             N'Tablet',    N'20 mg'),
(N'Controloc',            N'كونترولوك',            N'Pantoprazole Sodium',                                N'Tablet',    N'40 mg'),
(N'Losec',                N'لوزيك',                N'Omeprazole',                                         N'Capsule',   N'20 mg'),
(N'Risek',                N'رايزك',                N'Omeprazole',                                         N'Capsule',   N'20 mg'),
(N'Antodine',             N'أنتودين',              N'Famotidine',                                         N'Tablet',    N'20 mg'),
(N'Zantac',               N'زانتاك',               N'Ranitidine',                                         N'Tablet',    N'150 mg');

/* --- Batch 7: GIT motility / respiratory --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Buscopan',             N'بوسكوبان',             N'Hyoscine Butylbromide',                              N'Tablet',    N'10 mg'),
(N'Duspatalin',           N'دوسباتالين',           N'Mebeverine Hydrochloride',                           N'Capsule',   N'200 mg'),
(N'Motilium',             N'موتيليوم',             N'Domperidone',                                        N'Tablet',    N'10 mg'),
(N'Dompy',                N'دومبي',                N'Domperidone',                                        N'Tablet',    N'10 mg'),
(N'Primperan',            N'بريمبران',             N'Metoclopramide',                                     N'Tablet',    N'10 mg'),
(N'Ventolin Inhaler',     N'فنتولين بخاخ',         N'Salbutamol',                                         N'Inhaler',   N'100 mcg/dose'),
(N'Ventolin Syrup',       N'فنتولين شراب',         N'Salbutamol',                                         N'Syrup',     N'2 mg/5 ml'),
(N'Seretide Diskus',      N'سيريتايد ديسكس',       N'Fluticasone + Salmeterol',                           N'Inhaler',   N'250/50 mcg'),
(N'Symbicort Turbuhaler', N'سيمبيكورت',            N'Budesonide + Formoterol',                            N'Inhaler',   N'160/4.5 mcg'),
(N'Prospan',              N'بروسبان',              N'Ivy Leaf Dry Extract',                               N'Syrup',     N'7 mg/5 ml'),
(N'Mucosolvan',           N'ميكوسولفان',           N'Ambroxol Hydrochloride',                             N'Syrup',     N'30 mg/5 ml'),
(N'Bisolvon',             N'بيسولفون',             N'Bromhexine Hydrochloride',                           N'Tablet',    N'8 mg'),
(N'Rhinathiol',           N'رايناثيول',            N'Carbocisteine',                                      N'Syrup',     N'5%'),
(N'Strepsils',            N'ستربسيلز',             N'Amylmetacresol + Dichlorobenzyl Alcohol',            N'Lozenge',   N'0.6/1.2 mg');

/* --- Batch 8: allergy / ENT / ophthalmology --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Claritine',            N'كلاريتين',             N'Loratadine',                                         N'Tablet',    N'10 mg'),
(N'Claritine Syrup',      N'كلاريتين شراب',        N'Loratadine',                                         N'Syrup',     N'5 mg/5 ml'),
(N'Zyrtec',               N'زيرتك',                N'Cetirizine Hydrochloride',                           N'Tablet',    N'10 mg'),
(N'Telfast',              N'تلفاست',               N'Fexofenadine Hydrochloride',                         N'Tablet',    N'180 mg'),
(N'Aerius',               N'أريوس',                N'Desloratadine',                                      N'Tablet',    N'5 mg'),
(N'Otrivin',              N'أوتريفين',             N'Xylometazoline',                                     N'Nasal Spray', N'0.1%'),
(N'Nasonex',              N'نازونكس',              N'Mometasone Furoate',                                 N'Nasal Spray', N'50 mcg/dose'),
(N'Avamys',               N'أفاميس',               N'Fluticasone Furoate',                                N'Nasal Spray', N'27.5 mcg/dose'),
(N'Betadine Gargle',      N'بيتادين غرغرة',        N'Povidone Iodine',                                    N'Mouthwash', N'1%'),
(N'Tobrex',               N'توبريكس',              N'Tobramycin',                                         N'Eye Drops', N'0.3%'),
(N'Tobradex',             N'توبراديكس',            N'Tobramycin + Dexamethasone',                         N'Eye Drops', N'0.3% + 0.1%'),
(N'Maxitrol',             N'ماكسيتول',             N'Dexamethasone + Neomycin + Polymyxin B',             N'Eye Drops', N'0.1%'),
(N'Zymar',                N'زيمار',                N'Gatifloxacin',                                       N'Eye Drops', N'0.3%'),
(N'Tears Naturale',       N'دموع طبيعية',          N'Hypromellose',                                       N'Eye Drops', N'0.3%');

/* --- Batch 9: dermatology / gynaecology --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Candid B',             N'كانديد بي',            N'Clotrimazole + Beclomethasone',                      N'Cream',     N'1% + 0.025%'),
(N'Daktarin',             N'دكتارين',              N'Miconazole Nitrate',                                 N'Cream',     N'2%'),
(N'Canesten',             N'كانستين',              N'Clotrimazole',                                       N'Cream',     N'1%'),
(N'Lamisil',              N'لاميزيل',              N'Terbinafine',                                        N'Cream',     N'1%'),
(N'Fucidin',              N'فيوسيدين',             N'Fusidic Acid',                                       N'Cream',     N'2%'),
(N'Bactroban',            N'باكتروبان',            N'Mupirocin',                                          N'Ointment',  N'2%'),
(N'Betaderm',             N'بيتاديرم',             N'Betamethasone Valerate',                             N'Cream',     N'0.1%'),
(N'Diprosone',            N'ديبروسون',             N'Betamethasone Dipropionate',                         N'Cream',     N'0.05%'),
(N'Elocon',               N'إيلوكون',              N'Mometasone Furoate',                                 N'Cream',     N'0.1%'),
(N'Gyno-Daktarin',        N'جاينو دكتارين',        N'Miconazole Nitrate',                                 N'Vaginal Suppository', N'400 mg');

/* --- Batch 10: neurology / psychiatry --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Zoloft',               N'زولوفت',               N'Sertraline',                                         N'Tablet',    N'50 mg'),
(N'Prozac',               N'بروزاك',               N'Fluoxetine',                                         N'Capsule',   N'20 mg'),
(N'Cipralex',             N'سبراليكس',             N'Escitalopram',                                       N'Tablet',    N'10 mg'),
(N'Xanax',                N'زاناكس',               N'Alprazolam',                                         N'Tablet',    N'0.5 mg'),
(N'Neurontin',            N'نيورونتين',            N'Gabapentin',                                         N'Capsule',   N'300 mg'),
(N'Lyrica',               N'ليريكا',               N'Pregabalin',                                         N'Capsule',   N'75 mg'),
(N'Tegretol',             N'تجريتول',              N'Carbamazepine',                                      N'Tablet',    N'200 mg'),
(N'Depakine',             N'ديباكين',              N'Sodium Valproate',                                   N'Syrup',     N'200 mg/5 ml'),
(N'Stugeron',             N'ستيوجرون',             N'Cinnarizine',                                        N'Tablet',    N'25 mg'),
(N'Betaserc',             N'بيتاسيرك',             N'Betahistine Dihydrochloride',                        N'Tablet',    N'16 mg'),
(N'Dramamine',            N'درامامين',             N'Dimenhydrinate',                                     N'Tablet',    N'50 mg');

/* --- Batch 11: steroids / vitamins / urology --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Dexasone',             N'ديكسازون',             N'Dexamethasone Sodium Phosphate',                     N'Ampoule',   N'8 mg/2 ml'),
(N'Solu-Medrol',          N'سوليو ميدرول',         N'Methylprednisolone Sodium Succinate',                N'Vial',      N'500 mg'),
(N'Predsol',              N'بريدسول',              N'Prednisolone',                                       N'Tablet',    N'5 mg'),
(N'Cebion',               N'سيبيون',               N'Ascorbic Acid (Vitamin C)',                          N'Tablet',    N'500 mg'),
(N'Neurobion',            N'نيوروبيون',            N'Vitamin B Complex',                                  N'Ampoule',   N'3 ml'),
(N'Neurovit',             N'نيوروفيت',             N'Vitamin B Complex',                                  N'Tablet',    N'100 mg'),
(N'Milga',                N'ميلجا',                N'Vitamin B1 + B6 + B12',                              N'Ampoule',   N'3 ml'),
(N'Calcium Sandoz',       N'كالسيوم ساندوز',       N'Calcium Carbonate',                                  N'Tablet',    N'500 mg'),
(N'Devit-3',              N'ديفيت-3',              N'Cholecalciferol (Vitamin D3)',                       N'Drops',     N'2800 IU/ml'),
(N'Feroglobin',           N'فيروجلوبين',           N'Iron + Folic Acid + Vitamin B12',                    N'Capsule',   N'N/A'),
(N'Iberet Folic',         N'أيبيريت فوليك',        N'Iron + Folic Acid',                                  N'Tablet',    N'500 mg'),
(N'Tamsulin',             N'تامسولين',             N'Tamsulosin Hydrochloride',                           N'Capsule',   N'0.4 mg'),
(N'Proscar',              N'بروسكار',              N'Finasteride',                                        N'Tablet',    N'5 mg'),
(N'Urispas',              N'يوريسپاس',             N'Flavoxate Hydrochloride',                            N'Tablet',    N'200 mg'),
(N'Viagra',               N'فياجرا',               N'Sildenafil Citrate',                                 N'Tablet',    N'50 mg');

/* --- Batch 12: obstetrics / antiparasitic / herbal --- */
INSERT INTO #Meds (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength) VALUES
(N'Cialis',               N'سياليس',               N'Tadalafil',                                          N'Tablet',    N'20 mg'),
(N'Duphaston',            N'دوفاستون',             N'Dydrogesterone',                                     N'Tablet',    N'10 mg'),
(N'Progynova',            N'بروجينوفا',            N'Estradiol Valerate',                                 N'Tablet',    N'2 mg'),
(N'Clomid',               N'كلوميد',               N'Clomiphene Citrate',                                 N'Tablet',    N'50 mg'),
(N'Folic Acid',           N'فوليك أسيد',           N'Folic Acid',                                         N'Tablet',    N'5 mg'),
(N'Primolut N',           N'بريمولوت إن',          N'Norethisterone',                                     N'Tablet',    N'5 mg'),
(N'Vermox',               N'فيرموكس',              N'Mebendazole',                                        N'Tablet',    N'100 mg'),
(N'Zentel',               N'زنتل',                 N'Albendazole',                                        N'Tablet',    N'400 mg'),
(N'Biltricide',           N'بيلتريسيد',            N'Praziquantel',                                       N'Tablet',    N'600 mg'),
(N'Rowatinex',            N'رواتينكس',             N'Terpene Combination',                                N'Capsule',   N'N/A'),
(N'Cystone',              N'سيستون',               N'Herbal Blend',                                       N'Tablet',    N'N/A');

/* Insert only the medicines that do not exist yet (idempotent seed). */
INSERT INTO dbo.EgyptianMedicines (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength)
SELECT m.TradeNameEn, m.TradeNameAr, m.ActiveIngredient, m.Form, m.Strength
FROM #Meds AS m
WHERE NOT EXISTS
(
    SELECT 1
    FROM dbo.EgyptianMedicines AS e
    WHERE e.TradeNameEn = m.TradeNameEn
      AND e.Form        = m.Form
      AND e.Strength    = m.Strength
);

DROP TABLE #Meds;
GO

/* ---------------------------------------------------------------------------
   6) VERIFICATION OUTPUT
   --------------------------------------------------------------------------- */
PRINT '--- Verification ---';

SELECT t.name AS TableName, SUM(p.rows) AS RowCnt
FROM sys.tables AS t
INNER JOIN sys.partitions AS p
    ON p.object_id = t.object_id AND p.index_id IN (0, 1)
GROUP BY t.name
ORDER BY t.name;

SELECT
    (SELECT COUNT(*) FROM dbo.Clinics)           AS ClinicsCount,
    (SELECT COUNT(*) FROM dbo.Users)             AS UsersCount,
    (SELECT COUNT(*) FROM dbo.EgyptianMedicines) AS MedicinesCount;

SELECT name AS StoredProcedure
FROM sys.procedures
WHERE name IN (N'usp_CreateInvoice', N'usp_Dashboard')
ORDER BY name;

PRINT 'Phase 1 database script completed successfully.';
GO
