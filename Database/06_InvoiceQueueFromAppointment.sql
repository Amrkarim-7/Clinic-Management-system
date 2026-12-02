/* ============================================================================
   Clinic Management System - Stage 5, part B
   Invoice queue number derived from the linked appointment date.

   Business rule
   -------------
   - An invoice linked to an appointment belongs to the queue (business day) of
     that appointment: QueueDate = CAST(AppointmentDate AS DATE), and the daily
     number is allocated inside that queue date.
   - An invoice without an appointment uses @QueueDate when the caller supplies
     one, otherwise today's date.

   The queue number is still generated ONLY by dbo.usp_CreateInvoice with the
   atomic MERGE dbo.DailyQueueCounter WITH (HOLDLOCK) + UPDLOCK read inside the
   same transaction, so two simultaneous invoices can never receive the same
   number. InvoiceID remains the primary key and InvoiceDate remains the moment
   the invoice was created.

   This script is IDEMPOTENT: it can be executed repeatedly on the same database
   without errors. It does NOT modify the base script Database\01_CreateDatabase.sql;
   it only replaces the stored procedure with CREATE OR ALTER.

   Run with:
     sqlcmd -S . -E -C -I -b -f 65001 -i "Database\06_InvoiceQueueFromAppointment.sql"
   ============================================================================ */

SET NOCOUNT ON;
SET XACT_ABORT ON;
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

IF OBJECT_ID(N'dbo.Invoices', N'U') IS NULL
   OR OBJECT_ID(N'dbo.Appointments', N'U') IS NULL
   OR OBJECT_ID(N'dbo.DailyQueueCounter', N'U') IS NULL
BEGIN
    RAISERROR(N'Required tables (Invoices, Appointments, DailyQueueCounter) do not exist. Run Database\01_CreateDatabase.sql first.', 16, 1);
    RETURN;
END
GO

/* ---------------------------------------------------------------------------
   usp_CreateInvoice
   Creates an invoice and generates a concurrency-safe daily queue number.

   Queue date resolution:
     - @AppointmentID is not NULL -> the appointment date (read with
       UPDLOCK / HOLDLOCK inside the creation transaction),
     - @AppointmentID is NULL and @QueueDate is supplied -> @QueueDate,
     - @AppointmentID is NULL and @QueueDate is NULL -> today.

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

    /* The appointment must belong to the clinic. Its date is read again inside
       the transaction (see below) and always wins over @QueueDate. */
    IF @AppointmentID IS NOT NULL
       AND NOT EXISTS (SELECT 1 FROM dbo.Appointments WHERE AppointmentID = @AppointmentID AND ClinicID = @ClinicID)
    BEGIN
        RAISERROR(N'Appointment does not exist in this clinic.', 16, 1);
        RETURN;
    END

    /* Without an appointment: explicit date when supplied, otherwise today. */
    IF @AppointmentID IS NULL AND @QueueDate IS NULL
        SET @QueueDate = CAST(SYSDATETIME() AS DATE);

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

            /* The queue date of a linked invoice is the appointment date.
               The row lock keeps the date stable until the invoice is stored. */
            IF @AppointmentID IS NOT NULL
            BEGIN
                SELECT @QueueDate = CAST(a.AppointmentDate AS DATE)
                FROM dbo.Appointments a WITH (UPDLOCK, HOLDLOCK)
                WHERE a.AppointmentID = @AppointmentID
                  AND a.ClinicID      = @ClinicID;
            END

            IF @QueueDate IS NULL
                SET @QueueDate = CAST(SYSDATETIME() AS DATE);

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

PRINT N'dbo.usp_CreateInvoice updated: the queue date of a linked invoice follows the appointment date.';
GO
