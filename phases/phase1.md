PHASE 1: Database script only.

Write ONE complete T-SQL script (idempotent: safe to re-run) at /Database/01_CreateDatabase.sql that creates database ClinicDB with collation Arabic_CI_AS. Use NVARCHAR for all text. Include PKs, FKs, CHECK constraints, DEFAULTs, and indexes (at least on ClinicID, PatientID, dates, phone).

Tables:
1. Clinics(ClinicID, ClinicName, Address, Phone, LogoPath NULL, IsActive)
2. Users(UserID, ClinicID NULL for SuperAdmin, Username UNIQUE, PasswordHash, PasswordSalt, FullName, Role CHECK IN ('SuperAdmin','Doctor','Receptionist'), IsActive, FailedAttempts, LockoutUntil NULL, CreatedDate)
3. Patients(PatientID INT IDENTITY, ClinicID, FullName, DateOfBirth, Gender CHECK, Phone, Address, HeightCm, WeightKg, ChronicDiseases, Allergies, Notes, CreatedDate, IsDeleted default 0). Age is computed in code from DateOfBirth.
4. Appointments(AppointmentID, ClinicID, PatientID, DoctorID (FK Users), AppointmentDate DATETIME2, VisitType CHECK IN ('New','FollowUp'), ExamType, Status CHECK IN ('Booked','CheckedIn','Completed','Cancelled','NoShow'), Notes)
5. Prescriptions(PrescriptionID, ClinicID, PatientID, DoctorID, AppointmentID NULL, Diagnosis, Notes, CreatedDate)
6. PrescriptionItems(ItemID, PrescriptionID FK, MedicineName, Dose, Frequency, Duration, Instructions)
7. PatientFiles(FileID, ClinicID, PatientID, FileName, FileType, FileData VARBINARY(MAX), Description, UploadDate, UploadedBy). Files are stored INSIDE the database so multiple PCs can access them.
8. Invoices(InvoiceID, ClinicID, PatientID, AppointmentID NULL, QueueDate DATE, DailyQueueNumber INT, ExamFee, Discount, TotalAmount, AmountPaid, Remaining (computed), PaymentStatus CHECK IN ('Paid','Partial','Unpaid','Cancelled'), PaymentMethod CHECK IN ('Cash','Card','Wallet','Transfer'), InvoiceDate DATETIME2, CreatedBy, CancelReason NULL). UNIQUE (ClinicID, QueueDate, DailyQueueNumber).
9. Expenses(ExpenseID, ClinicID, ItemName, ExpenseDate, Amount, Description, CreatedBy)
10. EgyptianMedicines(MedicineID, TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength)
11. DailyQueueCounter(ClinicID, QueueDate, LastNumber, PRIMARY KEY(ClinicID, QueueDate))
12. AuditLog(LogID, ClinicID, UserID, Action, TableName, RecordID, Details, LogDate)

Also create:
- Stored procedure usp_CreateInvoice that generates DailyQueueNumber safely inside a TRANSACTION using UPDLOCK/HOLDLOCK on DailyQueueCounter (no duplicates under concurrency), inserts the invoice, and returns InvoiceID and DailyQueueNumber.
- Stored procedure usp_Dashboard(@ClinicID) returning today's patients, today's revenue, pending appointments.
- Seed: 1 sample clinic, a SuperAdmin user (password hash set later from the app, leave a placeholder with a comment), and at least 120 REAL common Egyptian medicines with English + Arabic trade names (Panadol, Augmentin, Cataflam, Voltaren, Brufen, Antinal, Flagyl, Concor, Glucophage, Nexium, Controloc, Cipro, Zithromax, Ventolin, Claritine, etc.), active ingredient, form, strength. Use multiple INSERT batches.
At the end, update PROGRESS.md with the table list and relationships.
