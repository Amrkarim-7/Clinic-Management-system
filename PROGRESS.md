# Progress log

Project: **Clinic Management System** â€” C# / .NET 8 WinForms + SQL Server (raw ADO.NET)
Last updated: Change request - newest-first default sorting + live search without Search buttons (2026-12-02)

---

## Phase 1 â€” Database script (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `/Database/01_CreateDatabase.sql` | Single idempotent T-SQL script: database, tables, constraints, indexes, 2 stored procedures, seed data, verification output. |
| `/PROGRESS.md` | This log. |

No C# code exists yet (Phase 1 is database-only), so `dotnet build` is not applicable â€” there is no `.sln` / `.csproj` in the workspace yet.

### How to run the script

```powershell
sqlcmd -S . -E -C -I -b -f 65001 -i "Database\01_CreateDatabase.sql"
```

* `-f 65001` â€” the file is UTF-8, this makes Arabic literals read correctly.
* `-I` â€” enables `QUOTED_IDENTIFIER` (also set inside the script; required by the
  `PERSISTED` computed columns).
* `-C` â€” trust the local server certificate (ODBC Driver 18 default is Encrypt=yes).
* The script is **safe to re-run**: every object is guarded by `OBJECT_ID` /
  `sys.indexes` checks and every seed row is guarded by `NOT EXISTS`.

**Status: executed successfully on the local instance (`MSSQLSERVER`, database `ClinicDB`, collation `Arabic_CI_AS`).**

---

### Tables and relationships

| # | Table | PK | Important constraints | Relationships |
|---|-------|----|-----------------------|---------------|
| 1 | `Clinics` | `ClinicID` IDENTITY | `UQ_Clinics_ClinicName`, `DF_Clinics_IsActive = 1` | root table |
| 2 | `Users` | `UserID` IDENTITY | `UQ_Users_Username`, `CK_Users_Role IN ('SuperAdmin','Doctor','Receptionist')`, `CK_Users_FailedAttempts >= 0` | `ClinicID â†’ Clinics` (NULL = SuperAdmin) |
| 3 | `Patients` | `PatientID` IDENTITY | `CK_Patients_Gender IN ('Male','Female')`, height/weight > 0, `DateOfBirth <= today`, `IsDeleted` default 0 | `ClinicID â†’ Clinics` |
| 4 | `Appointments` | `AppointmentID` IDENTITY | `CK_Appointments_VisitType IN ('New','FollowUp')`, `CK_Appointments_Status IN ('Booked','CheckedIn','Completed','Cancelled','NoShow')` | `ClinicID â†’ Clinics`, `PatientID â†’ Patients`, `DoctorID â†’ Users` |
| 5 | `Prescriptions` | `PrescriptionID` IDENTITY | â€” | `ClinicID â†’ Clinics`, `PatientID â†’ Patients`, `DoctorID â†’ Users`, `AppointmentID â†’ Appointments` (NULL allowed) |
| 6 | `PrescriptionItems` | `ItemID` IDENTITY | â€” | `PrescriptionID â†’ Prescriptions` |
| 7 | `PatientFiles` | `FileID` IDENTITY | `FileData VARBINARY(MAX)` (files stored in DB) | `ClinicID â†’ Clinics`, `PatientID â†’ Patients`, `UploadedBy â†’ Users` |
| 8 | `Invoices` | `InvoiceID` IDENTITY | `UQ_Invoices_Clinic_QueueDate_Number (ClinicID, QueueDate, DailyQueueNumber)`, status/method CHECKs, `Discount <= ExamFee`, `AmountPaid >= 0` | `ClinicID â†’ Clinics`, `PatientID â†’ Patients`, `AppointmentID â†’ Appointments` (NULL), `CreatedBy â†’ Users` |
| 9 | `Expenses` | `ExpenseID` IDENTITY | `CK_Expenses_Amount > 0` | `ClinicID â†’ Clinics`, `CreatedBy â†’ Users` |
| 10 | `EgyptianMedicines` | `MedicineID` IDENTITY | â€” (global catalogue, no ClinicID by design) | standalone |
| 11 | `DailyQueueCounter` | `(ClinicID, QueueDate)` composite | `LastNumber >= 0`, default 0 | `ClinicID â†’ Clinics` |
| 12 | `AuditLog` | `LogID` BIGINT IDENTITY | â€” | `ClinicID â†’ Clinics` (NULL allowed), `UserID â†’ Users` (NULL allowed) |

### Column notes

* All text columns are `NVARCHAR`. Dates: `DATE` for business dates (`DateOfBirth`, `QueueDate`, `ExpenseDate`), `DATETIME2(0)` for timestamps.
* `Patients` has no `Age` column â€” age is computed in code from `DateOfBirth` (as required).
* `Invoices.TotalAmount` = `ExamFee - Discount` (**PERSISTED computed column**).
  `Invoices.Remaining` = `ExamFee - Discount - AmountPaid` (**PERSISTED computed column**).
  They can never become inconsistent; the application must **never** insert/update them.
* `Patients.IsDeleted` implements soft delete; all patient queries must filter `IsDeleted = 0`.
* Money columns are `DECIMAL(18,2)`; height/weight are `DECIMAL(5,1)`.

### Indexes created

`Clinics(Phone)`; `Users(ClinicID)`, `Users(Role)`;
`Patients(ClinicID, IsDeleted)`, `Patients(Phone)`, `Patients(FullName)`, `Patients(ClinicID, CreatedDate)`;
`Appointments(ClinicID, AppointmentDate)`, `Appointments(PatientID, AppointmentDate)`, `Appointments(DoctorID, AppointmentDate)`, `Appointments(ClinicID, Status)`;
`Prescriptions(ClinicID, CreatedDate)`, `Prescriptions(PatientID, CreatedDate)`, `Prescriptions(DoctorID)`, `PrescriptionItems(PrescriptionID)`;
`PatientFiles(ClinicID, UploadDate)`, `PatientFiles(PatientID, UploadDate)`;
`Invoices(ClinicID, QueueDate)`, `Invoices(PatientID, InvoiceDate)`, `Invoices(InvoiceDate)`, `Invoices(ClinicID, PaymentStatus)`;
`Expenses(ClinicID, ExpenseDate)`;
`EgyptianMedicines(TradeNameEn)`, `(TradeNameAr)`, `(ActiveIngredient)`;
`AuditLog(ClinicID, LogDate)`, `AuditLog(UserID, LogDate)`.

---

### Stored procedures (public API for the DAL)

```sql
-- Creates an invoice and reserves the next daily queue number atomically.
-- Uses MERGE ... WITH (HOLDLOCK) on DailyQueueCounter inside a transaction,
-- with a retry loop for deadlock (1205) / duplicate key (2627, 2601).
-- Returns one result set: InvoiceID | DailyQueueNumber  (also via OUTPUT params)
dbo.usp_CreateInvoice
    @ClinicID         INT,
    @PatientID        INT,
    @ExamFee          DECIMAL(18,2),
    @CreatedBy        INT,
    @AppointmentID    INT           = NULL,
    @QueueDate        DATE          = NULL,      -- NULL => today
    @Discount         DECIMAL(18,2) = 0,
    @AmountPaid       DECIMAL(18,2) = 0,
    @PaymentMethod    NVARCHAR(20)  = N'Cash',   -- Cash|Card|Wallet|Transfer
    @InvoiceID        INT           = NULL OUTPUT,
    @DailyQueueNumber INT           = NULL OUTPUT
```

```sql
-- One row of daily KPIs for the dashboard.
-- Columns: TodayPatients, TodayRevenue, PendingAppointments,
--          TodayInvoices, OutstandingAmount
dbo.usp_Dashboard @ClinicID INT
```

Validation inside `usp_CreateInvoice`: fee/discount/amount sanity, clinic exists,
patient exists in that clinic and is not deleted, appointment (when supplied)
belongs to the clinic, payment method falls back to `Cash` if unknown.
`PaymentStatus` is derived: `AmountPaid >= Total â†’ 'Paid'`, `= 0 â†’ 'Unpaid'`, else `'Partial'`.

---

### Seed data

* **1 clinic**: `Ø¹ÙŠØ§Ø¯Ø© Ø§Ù„Ù†ÙˆØ± Ø§Ù„ØªØ®ØµØµÙŠØ©` (phone `01000000000`).
* **1 SuperAdmin**: `superadmin` / FullName `Ù…Ø¯ÙŠØ± Ø§Ù„Ù†Ø¸Ø§Ù…` / `ClinicID = NULL`.
  `PasswordHash` and `PasswordSalt` are **placeholders**
  (`PLACEHOLDER_HASH_SET_FROM_APP`, `PLACEHOLDER_SALT_SET_FROM_APP`).
  They must be replaced by the app with a real PBKDF2 (SHA256, â‰¥100 000 iterations,
  random salt) hash â€” the account intentionally cannot log in before that.
* **167 real Egyptian medicines** in `EgyptianMedicines` (English + Arabic trade name,
  active ingredient, form, strength) â€” e.g. Panadol, Panadol Extra, Adol, Cataflam,
  Voltaren, Brufen, Augmentin, Hibiotic, Zithromax, Cipro, Flagyl, Antinal, Concor,
  Glucophage, Nexium, Controloc, Ventolin, Claritine, Zyrtec, Telfast, Lasix, Lipitor,
  Januvia, Lantus, Euthyrox, Buscopan, Motilium, Prospan, Nasonex, Tobrex, Fucidin,
  Zoloft, Lyrica, Duphaston, Vermox â€¦ (12 INSERT batches + `NOT EXISTS` guard).

---

### Verification performed

| Check | Result |
|---|---|
| Script runs twice (idempotency) | âœ… no errors, no duplicate rows (167 medicines after 2+ runs) |
| Database + collation | âœ… `ClinicDB`, `Arabic_CI_AS` |
| Arabic round-trip (UTF-8 file â†’ NVARCHAR) | âœ… `TradeNameAr = N'Ø¨Ø§Ù†Ø§Ø¯ÙˆÙ„'` matches, all 167 rows start with an Arabic character |
| 12 tables, 2 procedures, all indexes | âœ… created |
| `usp_CreateInvoice` functional test (in a rolled-back transaction) | âœ… queue 1 then 2; `TotalAmount` 250 / `Remaining` 150 / `Partial`; second invoice `Paid` |
| `usp_CreateInvoice` concurrency test (8 parallel sessions) | âœ… 8 invoices, 8 **distinct** queue numbers 1â€¦8, counter `LastNumber = 8`, no errors |
| `usp_Dashboard` | âœ… returned `TodayRevenue = 300.00`, `TodayInvoices = 2`, `OutstandingAmount = 150.00` |
| Test data cleanup | âœ… database left with 1 clinic, 1 user, 167 medicines, 0 transactional rows |

---

### Assumptions made in Phase 1

1. **Money precision** is `DECIMAL(18,2)` everywhere; no floats.
2. **`Invoices.TotalAmount` / `Invoices.Remaining` are PERSISTED computed columns** so the
   amounts can never disagree with `ExamFee`, `Discount`, `AmountPaid`. DAL code must
   exclude them from INSERT/UPDATE lists and treat them as read-only.
3. **`PaymentStatus` is derived in `usp_CreateInvoice`** from the amounts; the DAL may still
   pass a corrected status through a direct UPDATE (e.g. collecting the remaining balance),
   keeping the CHECK constraint values.
4. **`Discount <= ExamFee`** is enforced (a discount larger than the exam fee is a data error).
5. **`Patients.Gender`** accepts only `Male` / `Female` (no "Other").
6. **`Patients.IsDeleted`** is soft delete; hard deletes are not used for patients.
7. **`Expenses.ExpenseDate` and `Invoices.QueueDate` are `DATE`**, not DATETIME â€” they are
   business days used for grouping/reporting.
8. **`EgyptianMedicines` is global** (no `ClinicID`): the drug catalogue is shared by all clinics.
9. **`AuditLog.ClinicID` and `AuditLog.UserID` are nullable** so SuperAdmin actions (no clinic)
   and deleted users can still be logged.
10. **Queue numbers restart every day per clinic** and are generated only by
    `usp_CreateInvoice` â€” the DAL must never compute them in code.
11. **Timestamps use `SYSDATETIME()`** (server local time) because the app is single-timezone
    (Egypt). No UTC conversion is applied to `CreatedDate`, `InvoiceDate`, etc.
12. **`LockoutUntil`** is `DATETIME2(0)` local time, set by the BLL after 5 failed logins.
13. The sample clinic/medicines are seed data only; they are not required by the business logic.

---

### Localization keys added

None in this phase (no UI). Localization dictionary will start in Phase 2/3.

---

## Phase 2 â€” Solution foundation (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `ClinicManagement.sln` | Classic Visual Studio 2022 solution (Format 12.00). |
| `ClinicManagement.csproj` | `net8.0-windows`, `UseWindowsForms`, nullable + implicit usings. Packages: `Microsoft.Data.SqlClient` 5.2.2, `ClosedXML` 0.104.2 (the only two allowed). `appsettings.json` is copied to the output folder. |
| `appsettings.json` | Database + application settings (server, database, authentication, language, printing, backup). Empty `Database.Server` â‡’ first run. |
| `Program.cs` | Entry point: logging, global exception handlers, config load, connection check, `MainForm`. |
| `Models/Clinic.cs` | `Clinic`. |
| `Models/User.cs` | `User` + `UserRoles` (SuperAdmin / Doctor / Receptionist). |
| `Models/Patient.cs` | `Patient` (Age + BMI calculated in code). |
| `Models/Appointment.cs` | `Appointment` + `AppointmentStatuses` + `VisitTypes`. |
| `Models/Invoice.cs` | `Invoice` + `InvoiceStatuses` + `PaymentMethods`. |
| `Models/Prescription.cs` | `Prescription` (+ `List<PrescriptionItem>`). |
| `Models/PrescriptionItem.cs` | `PrescriptionItem`. |
| `Models/PatientFile.cs` | `PatientFile` (bytes stored in the DB). |
| `Models/Expense.cs` | `Expense`. |
| `Models/Medicine.cs` | `Medicine` (global catalogue). |
| `Helpers/AppConfig.cs` | `DatabaseSettings`, `ApplicationSettings`, `AppSettings`, `AppConfig` (load / save / build connection string). |
| `Helpers/Logger.cs` | `LogLevel` + `Logger` (daily file in `/Logs`, 30-day retention, never throws). |
| `Helpers/PasswordHasher.cs` | PBKDF2-HMAC-SHA256 (150 000 iterations, 32-byte salt, 32-byte hash). |
| `Helpers/Session.cs` | `Session` (CurrentUser, ClinicID, Role, Language, SignIn/SignOut). |
| `Helpers/PermissionService.cs` | `Permission`, `AppModule`, `PermissionService` (role â†’ permission map, module list, user management rules). |
| `Helpers/Localization.cs` | `Localization` engine + `L` alias + **532** AR/EN keys. |
| `Helpers/UiStyle.cs` | `UiStyle` (maroon/white palette, fonts, grid/button/textbox/form styles). |
| `DAL/Db.cs` | `Db` async ADO.NET helper + `DbConnectionTestResult`. |
| `DAL/DbTransactionScope.cs` | `DbTransactionScope` (one connection + one transaction). |
| `BLL/ServiceResult.cs` | `ServiceResult` / `ServiceResult<T>` (BLL result type for later phases). |
| `UI/BaseUserControl.cs` | Base class for every screen (language + RTL + permissions + safe async). |
| `UI/MainForm.cs` | Shell: maroon header + `panelContainer` (Dock = Fill) + `ShowModule(Control)`. |
| `UI/ConnectionSettingsForm.cs` | First-run / maintenance connection window with "Test Connection". |
| `UI/PlaceholderControl.cs` | Centered placeholder screen (also used by Phase 3 for pending modules). |
| `Resources/README.md` | Where logos / icons / fonts belong. |

### Public API created

**`ClinicManagement.DAL.Db`** (all queries parameterized, all I/O async)

```csharp
static string ConnectionString { get; set; }
static int DefaultCommandTimeoutSeconds { get; set; }
static void Configure(string? connectionString);

static Task<int>    ExecuteNonQueryAsync(string sql, params SqlParameter[] parameters);
static Task<int>    ExecuteNonQueryAsync(string sql, int commandTimeoutSeconds, params SqlParameter[] parameters);
static Task<object?> ExecuteScalarAsync(string sql, params SqlParameter[] parameters);
static Task<T?>     ExecuteScalarAsync<T>(string sql, params SqlParameter[] parameters);
static Task<DataTable> GetDataTableAsync(string sql, params SqlParameter[] parameters);
static Task<DataTable> GetDataTableAsync(string sql, int commandTimeoutSeconds, params SqlParameter[] parameters);
static Task<SqlDataReader> ExecuteReaderAsync(string sql, params SqlParameter[] parameters);
static Task<T>      ExecuteReaderAsync<T>(string sql, Func<SqlDataReader, Task<T>> mapRow, params SqlParameter[] parameters);

static SqlParameter Param(string name, object? value);
static SqlParameter Param(string name, SqlDbType type, object? value);
static SqlParameter ParamInt(string name, int? value);
static SqlParameter ParamDate(string name, DateTime? value);

static Task ExecuteInTransactionAsync(Func<DbTransactionScope, Task> work,
                                      IsolationLevel isolationLevel = IsolationLevel.ReadCommitted);
static Task<DbConnectionTestResult> TestConnectionAsync(string? connectionString, int timeoutSeconds = 15);
static DbConnectionTestResult TestConnection(string? connectionString, int timeoutSeconds = 15);
```

**`ClinicManagement.DAL.DbTransactionScope`**

```csharp
static Task<DbTransactionScope> BeginAsync(IsolationLevel isolationLevel = IsolationLevel.ReadCommitted);
SqlConnection Connection { get; }   SqlTransaction Transaction { get; }   bool IsCompleted { get; }
Task<int> ExecuteNonQueryAsync(string sql, params SqlParameter[] parameters);
Task<object?> ExecuteScalarAsync(string sql, params SqlParameter[] parameters);
Task<DataTable> GetDataTableAsync(string sql, params SqlParameter[] parameters);
Task<SqlDataReader> ExecuteReaderAsync(string sql, params SqlParameter[] parameters);
Task CommitAsync();  Task RollbackAsync();  ValueTask DisposeAsync();
```

**`ClinicManagement.Helpers.AppConfig`**

```csharp
static string FilePath { get; }   static AppSettings Current { get; }
static bool IsConfigured { get; } static string ConnectionString { get; }
static void Load();               static void Save();
static void ApplyDatabaseSettings(DatabaseSettings settings);
static void SetLanguage(string language);
static string BuildConnectionString(DatabaseSettings settings);
// DatabaseSettings: Server, Database, IntegratedSecurity, UserName, Password,
//                   Encrypt, TrustServerCertificate, ConnectTimeout, Clone()
// ApplicationSettings: Language, ReceiptPrinter, InvoicePrinter, UseA4ForInvoices,
//                      AutoBackupOnExit, BackupFolder, DefaultClinicID
```

**`ClinicManagement.Helpers.Logger`** â€” `LogDirectory`, `CurrentLogFile`, `Info`, `Warn`/`Warning`, `Error(string, Exception?)`, `Log(LogLevel, string, Exception?)`.

**`ClinicManagement.Helpers.PasswordHasher`**

```csharp
const int Iterations = 150_000;  const int SaltSizeBytes = 32;
const int HashSizeBytes = 32;    const int MinimumPasswordLength = 8;
static (string Hash, string Salt) CreateHash(string password);
static bool Verify(string? password, string? storedHash, string? storedSalt);
static bool IsPlaceholder(string? storedValue);
static string GenerateSalt();
static bool MeetsPolicy(string? password, out string errorKey);
```

**`ClinicManagement.Helpers.Session`** â€” `CurrentUser`, `ClinicID`, `ClinicIdRequired`, `Role`, `Username`, `FullName`, `DisplayName`, `ClinicName`, `IsAuthenticated`, `IsSuperAdmin`, `IsDoctor`, `IsReceptionist`, `Language`, `IsRightToLeft`, `SignIn(User)`, `SignOut()`, events `SignedIn` / `SignedOut`.

**`ClinicManagement.Helpers.PermissionService`**

```csharp
enum Permission { DashboardView, DashboardFinancials,
    PatientsView, PatientsCreate, PatientsEdit, PatientsDelete,
    AppointmentsView, AppointmentsManage, QueueView, QueueCheckIn,
    BillingView, BillingCreate, BillingCollectPayment, BillingCancel,
    PrescriptionsView, PrescriptionsManage, PatientFilesView, PatientFilesManage,
    MedicinesView, MedicinesManage, ExpensesView, ExpensesManage,
    ReportsView, ReportsExport, ClinicsView, ClinicsManage,
    UsersView, UsersManage, UsersManageReceptionists,
    SettingsManage, AuditLogView, BackupRestore, PrintDocuments }

enum AppModule { Dashboard, Patients, Appointments, DailyQueue, Billing,
    Prescriptions, PatientFiles, Medicines, Expenses, Reports, Clinics,
    Users, Settings, AuditLog, Backup }

static IReadOnlyCollection<Permission> GetPermissions(string? role);
static bool HasPermission(string? role, Permission permission);
static bool Can(User? user, Permission permission);
static bool CurrentUserCan(Permission permission);
static void Ensure(Permission permission);           // throws UnauthorizedAccessException
static void EnsureModule(AppModule module);
static IReadOnlyList<AppModule> GetModules(string? role);
static IReadOnlyList<AppModule> GetCurrentUserModules();
static bool CanAccessModule(string? role, AppModule module);
static string GetModuleTitleKey(AppModule module);
static bool CanManageUser(User? currentUser, User? targetUser);
static bool CurrentUserCanManageUser(User? targetUser);
```

**`ClinicManagement.Helpers.Localization` / `L`**

```csharp
static event EventHandler? LanguageChanged;
static string CurrentLanguage { get; }        static bool IsRightToLeft { get; }
static CultureInfo FormatCulture { get; }     static int KeyCount { get; }
static void SetLanguage(string? language);            // no save
static void SetLanguageAndSave(string? language);     // used by L.SetLanguage
static string NormalizeLanguage(string? language);
static string T(string key);                          // L.T("key")
static string T(string key, params object?[] args);   // L.T("key", arg1, arg2)
static string GetString(string key, string language);
static bool HasKey(string key);
static void ApplyRtl(Control? control);               // recursive RTL/LTR
static void RefreshOpenForms();
static string FormatDate(DateTime) / FormatDateTime(DateTime) / FormatTime(DateTime) / FormatMoney(decimal);
// L: T, T(...,args), CurrentLanguage, IsRtl, GetString, SetLanguage, LanguageChanged, ApplyRtl
```

**`ClinicManagement.Helpers.UiStyle`** â€” colours (`Maroon` #800000, `MaroonDark`, `MaroonLight`, `MaroonSoft`, `Background`, `CardBackground`, `Border`, `TextPrimary`, `TextMuted`, `GridLine`, `GridAlternateRow`, `GridSelectionBack/Fore`, `Danger`, `Success`, `Warning`), fonts (`DefaultFont`, `SmallFont`, `BoldFont`, `HeaderFont`, `TitleFont`, `KpiValueFont`, `MonoFont`), `StyleForm`, `CreateHeaderPanel`, `CreateHeaderLabel`, `StylePrimaryButton`, `StyleSecondaryButton`, `StyleDangerButton`, `StyleNavButton`, `StyleLinkButton`, `StyleTextBox`, `StyleFieldLabel`, `StyleHintLabel`, `StyleDangerLabel`, `StyleTitleLabel`, `StyleCard`, `StyleGrid`, `CenterGridColumn`, `AlignNumberColumn`, `MoneyGridColumn`.

**`ClinicManagement.UI.BaseUserControl`** â€” `TitleKey`, `Title`, `IsBusy`, `ApplyLanguage()`, `ApplyDirection()`, `Can(Permission)`, `DenyAccess()`, `ShowInfo/Success/Warning/Error`, `ShowUnexpectedError`, `Confirm`, `RunSafeAsync(Func<Task>, string? successMessage)`, `SetBusy(bool)`.

**`ClinicManagement.UI`** â€” `MainForm.ShowModule(Control)`; `ConnectionSettingsForm(bool firstRun = false)`; `PlaceholderControl(string titleKey, string? descriptionKey = null)`.

**Models** â€” plain POCOs with the exact column names of Phase 1. `Patient.Age`, `Patient.Bmi`, `Patient.HasAllergies`, `User.IsLockedOut`, `User.LockoutMinutesRemaining`, `Invoice.PaymentStatusDisplayKey`, `Appointment.StatusDisplayKey`, `Medicine.DisplayName(language)`, `Medicine.SearchLabel(language)`, `PatientFile.FileSizeBytes`. Join-only fields: `ClinicName`, `PatientName`, `DoctorName`, `CreatedByName`, `UploadedByName`.

**`ClinicManagement.BLL.ServiceResult` / `ServiceResult<T>`** â€” `Success`, `Message`, `Ok`, `Fail`, `FailKey`, `Data`, `FromData`, `Error`, `ErrorKey`.

### Localization keys added (532 keys, Arabic + English)

Both dictionaries are generated from ONE table (`Localization.Seed`), so a key can never exist in only one language. `Localization.KeyCount` = **532**.

| Prefix | Keys | Content |
|---|---|---|
| `app.` | 3 | application title / version |
| `common.` | 111 | buttons, fields, statuses, payment methods, currency |
| `nav.` | 16 | side-navigation modules |
| `login.` | 19 | login screen + first-run admin password |
| `conn.` | 22 | connection settings form |
| `main.` | 15 | shell header, logout, language switch |
| `dashboard.` | 11 | KPI cards |
| `patients.` | 38 | patients module + validation |
| `appointments.` | 33 | appointments + statuses |
| `queue.` | 8 | daily queue |
| `billing.` | 37 | invoices, payment status/method, printing |
| `prescriptions.` | 31 | prescriptions + allergy warning |
| `medicines.` | 15 | medicine dictionary |
| `files.` | 17 | patient files |
| `expenses.` | 15 | expenses |
| `reports.` | 27 | financial reports |
| `clinics.` | 16 | clinics administration |
| `users.` | 30 | users administration |
| `settings.` | 13 | settings screen |
| `audit.` | 10 | audit log viewer |
| `backup.` | 12 | backup / restore |
| `msg.` | 21 | general messages / errors |
| `grid.` | 4 | paging + row selection |
| `ui.` | 2 | search result counters |
| `validation.` | 6 | generic field validation |

Missing keys fall back to the other language, then return the key itself and are logged once (never an empty label).

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (solution and folder) | âœ… **0 errors, 0 warnings** |
| Localization | âœ… 532 keys; EN + AR lookups; formatted keys; missing-key fallback |
| PBKDF2 | âœ… correct password `True`, wrong password `False`, Phase-1 placeholder `False`, 44-char Base64 hash/salt |
| Permission matrix | âœ… SuperAdmin 15 modules, Doctor 13, Receptionist 5; Receptionist cannot see prescriptions/reports |
| Live SQL Server (`.\ClinicDB`) | âœ… connection test OK; `EgyptianMedicines` = 167; `GetDataTableAsync`; `ExecuteReaderAsync`; `usp_Dashboard` |
| Transactions | âœ… forced rollback left `AuditLog` unchanged; commit inserted; cleanup removed the row |
| Parameter reuse | âœ… the same `SqlParameter[]` used twice in a row |
| UI shell (Arabic) | âœ… screenshot: maroon header, RTL, right-aligned title, mirrored buttons, centered placeholder |
| Connection form (English LTR) | âœ… screenshot: all fields + Test/Save/Cancel |
| Runtime language switch (button click, no restart) | âœ… screenshot: form flipped to Arabic RTL, all texts translated, layout mirrored |
| Connection failure message | âœ… localized prefix + SQL error details shown; exception logged |

### How to run

```powershell
dotnet build
dotnet run
```

* The machine currently has only the .NET **10** runtime/SDK; the project targets
  `net8.0-windows`. Building works out of the box (the .NET 8 targeting packs are
  restored from NuGet). To *run* without installing the .NET 8 Desktop Runtime:

```powershell
$env:DOTNET_ROLL_FORWARD='LatestMajor'; dotnet run
```

* On first start (empty `Database.Server`) the Connection Settings window appears.
  Defaults: server `.`, database `ClinicDB`, Windows Authentication.
* `appsettings.json` is written next to the executable (`bin\Debug\net8.0-windows\`).
* Logs: `bin\Debug\net8.0-windows\Logs\yyyy-MM-dd.log`.

### Assumptions made in Phase 2

1. **One project, three layers as folders** (`/UI`, `/BLL`, `/DAL`, `/Models`, `/Helpers`,
   `/Resources`) plus `/Database` â€” exactly the structure required by `AGENTS.md`.
   A classic `.sln` (Format 12.00) is provided because the .NET 10 SDK generates
   `.slnx` by default and older Visual Studio 2022 versions cannot open it.
2. **First run** = `Database.Server` is empty in `appsettings.json`. The form
   pre-fills `.` / `ClinicDB`, so a local default instance works with one click.
3. **The SQL password is stored as plain text** in `appsettings.json`. Windows
   Authentication is the default; DPAPI would require an extra NuGet package, which
   the project rules forbid.
4. **The connection is verified at startup.** If it fails, the message is shown and
   the settings window is opened again; the app never starts with a broken connection.
5. **Arabic is the default UI language** (`"Language": "ar"`). Language changes are
   persisted immediately to `appsettings.json`; date/money formatting uses `ar-EG` /
   `en-US`, but user input is never parsed with a culture-specific parser.
6. **`MainForm` is a shell in Phase 2**: maroon header + `panelContainer` (Dock = Fill)
   + `ShowModule(Control)`. Phase 3 adds the permission-driven side navigation and the
   login flow; for now the logout button confirms and closes the application.
7. **Permission details chosen for later phases**: Receptionist may create/edit
   patients and invoices but may not delete patients or cancel invoices; Doctor gets
   `UsersView` + `UsersManageReceptionists` (own clinic only, enforced by
   `PermissionService.CanManageUser`) and `AuditLogView`; only SuperAdmin gets
   `UsersManage`, `ClinicsManage` and `BackupRestore`.
8. **`Db.ExecuteReaderAsync` returns a reader that owns its connection**
   (`CommandBehavior.CloseConnection`); callers must dispose the reader. The command
   object is left to the GC because `SqlDataReader` exposes no `Disposed` event in
   .NET 8 â€” no connection is leaked.
9. **`Db` parameters are released after execution** (`Parameters.Clear()` in `finally`),
   so the same `SqlParameter[]` can be reused safely (verified).
10. **`Invoices.TotalAmount` / `Invoices.Remaining` are read-only** in the model; the DAL
    must never insert/update them (they are computed columns, Phase 1).
11. **`ApplyRtl` handles `Form`, `TabControl`, `ListView` and `TreeView`**; `PropertyGrid`
    has no `RightToLeftLayout` in .NET 8 and is skipped.
12. **Log retention is 30 days**, one file per day, thread-safe, and logging failures
    are swallowed on purpose.
13. **`ServiceResult` in `/BLL`** is the standard return type for BLL methods in later
    phases (no message boxes in the BLL).
14. **`Resources`** holds optional runtime assets (clinic logos, nav icons). Nothing is
    embedded yet; clinic logos are read from `Clinics.LogoPath`.
15. **The database script of Phase 1 is unchanged** and remains the single source of
    truth for the schema.

### Notes for Phase 3

* `Session.SignIn(user)` / `Session.SignOut()` are ready; `LoginForm` should call
  `PermissionService` only for the navigation, never for authentication.
* `MainForm.ShowModule(control)` replaces and disposes the previous screen; every
  screen derives from `BaseUserControl` and overrides `ApplyLanguage()`.
* The first-run SuperAdmin password setup must replace the Phase-1 placeholder hash;
  `PasswordHasher.IsPlaceholder(...)` detects it.
* Navigation buttons: `PermissionService.GetCurrentUserModules()` +
  `PermissionService.GetModuleTitleKey(module)` + `UiStyle.StyleNavButton(button)`.
* `Db.ParamInt` / `Db.ParamDate` must be used for nullable `int` / `DateTime`
  parameters so SQL Server does not see an `NVARCHAR` NULL.

---

## Phase 3 â€” Login, shell and administration (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `DAL/UserDAL.cs` | All `Users` SQL: read by username/id, filtered list (clinic + role + search), username uniqueness, SuperAdmin counters, placeholder-SuperAdmin lookup, insert/update, password update, login state (failed attempts / lockout), activate. |
| `DAL/ClinicDAL.cs` | All `Clinics` SQL: list (with optional search), read by id, name uniqueness, active counter, users-per-clinic counter, insert/update, activate. |
| `DAL/AuditLogDAL.cs` | `AuditLog` insert (security/admin actions) + recent-entries reader (DataTable, used by the Phase 8 viewer). |
| `BLL/AuthBLL.cs` | Authentication: PBKDF2 verification, 5-attempt / 5-minute lockout, inactive user/clinic refusal, placeholder detection, first-run setup, default clinic hint, logout. |
| `BLL/ClinicBLL.cs` | Clinic validation + persistence, "at least one active clinic" rule, audit logging. |
| `BLL/UserBLL.cs` | User validation + persistence, role/clinic scoping (Doctor â‡’ Receptionist of own clinic only), last-SuperAdmin protection, password reset, unlock, audit logging. |
| `BLL/AuditBLL.cs` | Single entry point for writing audit entries (`Action*` constants + `LogAsync`). |
| `UI/LoginForm.cs` | Login window: username, password, runtime language toggle, clinic name, first-run hint, lockout messages. |
| `UI/FirstRunSetupForm.cs` | One-time SuperAdmin password setup (seeded account becomes usable). |
| `UI/PasswordPromptForm.cs` | "Reset password" dialog (password + confirmation). |
| `UI/ClinicEditForm.cs` | Add/edit clinic dialog (name, address, phone, logo path, active). |
| `UI/UserEditForm.cs` | Add/edit user dialog (username, full name, role, clinic, password, active). |
| `UI/ClinicsControl.cs` | SuperAdmin clinics screen: search, grid, add/edit/activate-deactivate. |
| `UI/UsersControl.cs` | Users screen: search + role/clinic filters, grid, add/edit, reset password, activate/deactivate, unlock. |
| `UI/ModuleFactory.cs` | Maps `AppModule` â†’ screen (`ClinicsControl`, `UsersControl`, `PlaceholderControl`). |
| `UI/MainForm.cs` | **Rewritten**: maroon header (user, role, clinic, language, logout), permission-driven side navigation (left EN / right AR), `panelContainer`, module switching. |
| `Program.cs` | **Rewritten**: logging â†’ config â†’ connection â†’ first-run setup â†’ login/shell loop (logout re-opens the login window without restarting). |

### Files modified

| File | Change |
|---|---|
| `Models/User.cs` | Added `ClinicIsActive` (join-only flag) so a deactivated clinic blocks its users at login. |
| `Helpers/UiStyle.cs` | Added `CreateDialogButtonBar(...)` (docked Save/Cancel bar, never clipped) and `CreateToolbar()` (wrapping toolbar); `ComboBox` now uses `FlatStyle.Standard` because the flat style does not paint its border in RTL. |
| `Helpers/Localization.cs` | **27** new AR/EN keys (see below). |
| `PROGRESS.md` | This section. |

### Public API created

**`ClinicManagement.DAL.UserDAL`**

```csharp
static Task<User?> GetByUsernameAsync(string username);
static Task<User?> GetByIdAsync(int userId);
static Task<List<User>> GetAllAsync(int? clinicId, string? role, string? search);
static Task<bool> UsernameExistsAsync(string username, int? excludeUserId = null);
static Task<int>  CountSuperAdminsAsync();
static Task<int>  CountActiveSuperAdminsAsync();
static Task<User?> GetPlaceholderSuperAdminAsync();
static Task<int>  InsertAsync(User user);
static Task<int>  UpdateAsync(User user);
static Task<int>  UpdatePasswordAsync(int userId, string passwordHash, string passwordSalt);
static Task<int>  UpdateLoginStateAsync(int userId, int failedAttempts, DateTime? lockoutUntil);
static Task<int>  ResetLoginStateAsync(int userId);
static Task<int>  SetActiveAsync(int userId, bool isActive);
```

**`ClinicManagement.DAL.ClinicDAL`**

```csharp
static Task<List<Clinic>> GetAllAsync(bool includeInactive = true, string? search = null);
static Task<Clinic?> GetByIdAsync(int clinicId);
static Task<bool> NameExistsAsync(string clinicName, int? excludeClinicId = null);
static Task<int>  CountActiveAsync();
static Task<int>  CountUsersAsync(int clinicId);
static Task<int>  InsertAsync(Clinic clinic);
static Task<int>  UpdateAsync(Clinic clinic);
static Task<int>  SetActiveAsync(int clinicId, bool isActive);
```

**`ClinicManagement.DAL.AuditLogDAL`** â€” `InsertAsync(int? clinicId, int? userId, string action, string tableName, int? recordId, string? details)`, `GetRecentAsync(int? clinicId, int take)`.

**`ClinicManagement.BLL.AuthBLL`**

```csharp
const int MaxFailedAttempts = 5;
static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
const string DefaultAdminUsername = "admin";

static Task<ServiceResult<User>> LoginAsync(string? username, string? password);
static Task LogoutAsync();
static Task<bool> IsFirstRunSetupRequiredAsync();
static Task<string> GetPendingSetupUsernameAsync();
static Task<string> GetDefaultClinicNameAsync();
static Task<ServiceResult<User>> SetupSuperAdminAsync(string? username, string? password, string? confirmPassword);
```

**`ClinicManagement.BLL.ClinicBLL`**

```csharp
const int MaxNameLength = 150;  MaxAddressLength = 300;  MaxPhoneLength = 30;
static Task<ServiceResult<List<Clinic>>> GetAllAsync(string? search = null);
static Task<ServiceResult<Clinic>> GetByIdAsync(int clinicId);
static Task<ServiceResult<Clinic>> SaveAsync(Clinic clinic);          // insert when ClinicID <= 0
static Task<ServiceResult> SetActiveAsync(int clinicId, bool isActive);
static Task<int> CountUsersAsync(int clinicId);
static ServiceResult Validate(Clinic clinic);
```

**`ClinicManagement.BLL.UserBLL`**

```csharp
const int MaxUsernameLength = 50;  MaxFullNameLength = 150;  MinUsernameLength = 3;
static Task<ServiceResult<List<User>>> GetAllAsync(int? clinicId, string? role, string? search);
static Task<ServiceResult<User>> GetByIdAsync(int userId);
static Task<ServiceResult<List<Clinic>>> GetAssignableClinicsAsync();
static IReadOnlyList<string> GetAssignableRoles();
static Task<ServiceResult<User>> CreateAsync(User user, string? password, string? confirmPassword);
static Task<ServiceResult> UpdateAsync(User user);
static Task<ServiceResult> ResetPasswordAsync(int userId, string? password, string? confirmPassword);
static Task<ServiceResult> SetActiveAsync(int userId, bool isActive);
static Task<ServiceResult> UnlockAsync(int userId);
static ServiceResult Validate(User user, bool isNew);
```

**`ClinicManagement.BLL.AuditBLL`** â€” `LogAsync(int? clinicId, int? userId, string action, string tableName, int? recordId, string? details)` + `Action*` constants (`Login`, `LoginFailed`, `LoginLocked`, `Logout`, `PasswordReset`, `FirstRunSetup`, `UserCreated/Updated/Activated/Deactivated/Unlocked`, `ClinicCreated/Updated/Activated/Deactivated`).

**`ClinicManagement.UI.MainForm`**

```csharp
public bool LogoutRequested { get; }        // set when the user clicks "Logout"
public AppModule? CurrentModule { get; }
public void ShowModule(AppModule module);   // permission-checked, built through ModuleFactory
public void ShowModule(Control control);    // replaces + disposes the previous screen
```

**`ClinicManagement.UI.ModuleFactory`** â€” `static Control Create(AppModule module)`.

### Security / behaviour rules implemented

* PBKDF2-HMAC-SHA256 (150 000 iterations, 32-byte random salt, 32-byte hash) â€” never MD5/SHA1.
* 5 failed logins â‡’ account locked for 5 minutes (`Users.FailedAttempts`, `Users.LockoutUntil`); a successful login resets both; an expired lockout resets the counter.
* Login refuses: unknown username, wrong password, inactive user, user of a deactivated clinic (`login.clinicInactive`), placeholder password (`login.setupRequired`).
* Every security/admin action is written to `AuditLog` (login, failed login, lockout, logout, password reset, first-run setup, user/clinic CRUD).
* A Doctor may only see/manage `Receptionist` accounts of his own clinic â€” enforced in `UserBLL` (the UI input is overridden, not trusted).
* The last active SuperAdmin can neither be deactivated nor demoted.
* The last active clinic cannot be deactivated.
* First run: the seeded `superadmin` (placeholder hash) is renamed to the chosen username and given a real hash, or an `admin` SuperAdmin is created when no SuperAdmin exists.

### Localization keys added (27 keys â†’ **559** total)

| Key | English | Arabic |
|---|---|---|
| `login.setupRequired` | administrator has no password yet | Ø­Ø³Ø§Ø¨ Ø§Ù„Ù…Ø¯ÙŠØ± Ù„ÙŠØ³ Ù„Ù‡ ÙƒÙ„Ù…Ø© Ù…Ø±ÙˆØ± Ø¨Ø¹Ø¯ |
| `login.clinicInactive` | clinic is deactivated | Ø§Ù„Ø¹ÙŠØ§Ø¯Ø© Ù…Ø¹Ø·Ù„Ø© |
| `login.setupNotRequired` | administrator already configured | ØªÙ… Ø¥Ø¹Ø¯Ø§Ø¯ Ø­Ø³Ø§Ø¨ Ø§Ù„Ù…Ø¯ÙŠØ± Ø¨Ø§Ù„ÙØ¹Ù„ |
| `login.adminUsername` | administrator username | Ø§Ø³Ù… Ù…Ø³ØªØ®Ø¯Ù… Ù…Ø¯ÙŠØ± Ø§Ù„Ù†Ø¸Ø§Ù… |
| `login.firstRunHint` | setup is shown only once | ÙŠØ¸Ù‡Ø± Ø§Ù„Ø¥Ø¹Ø¯Ø§Ø¯ Ù…Ø±Ø© ÙˆØ§Ø­Ø¯Ø© ÙÙ‚Ø· |
| `clinics.validation.nameExists` | another clinic uses this name | ØªÙˆØ¬Ø¯ Ø¹ÙŠØ§Ø¯Ø© Ø£Ø®Ø±Ù‰ Ø¨Ù†ÙØ³ Ø§Ù„Ø§Ø³Ù… |
| `clinics.cannotDeactivateLast` | at least one clinic must stay active | ÙŠØ¬Ø¨ Ø£Ù† ØªØ¸Ù„ Ø¹ÙŠØ§Ø¯Ø© ÙˆØ§Ø­Ø¯Ø© Ø¹Ù„Ù‰ Ø§Ù„Ø£Ù‚Ù„ Ù†Ø´Ø·Ø© |
| `users.activate` / `users.deactivate` | Activate / Deactivate | ØªÙØ¹ÙŠÙ„ / ØªØ¹Ø·ÙŠÙ„ |
| `users.activated` / `users.deactivated` | user activated / deactivated | ØªÙ… ØªÙØ¹ÙŠÙ„ / ØªØ¹Ø·ÙŠÙ„ Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… |
| `users.cannotManage` | you cannot manage this user | Ù„Ø§ ÙŠÙ…ÙƒÙ†Ùƒ Ø¥Ø¯Ø§Ø±Ø© Ù‡Ø°Ø§ Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… |
| `users.lastSuperAdmin` | last SuperAdmin protection | Ù„Ø§ ÙŠÙ…ÙƒÙ† ØªØ¹Ø·ÙŠÙ„ Ø¢Ø®Ø± Ù…Ø¯ÙŠØ± Ù†Ø¸Ø§Ù… |
| `users.unlocked` | account unlocked | ØªÙ… ÙØªØ­ Ù‚ÙÙ„ Ø§Ù„Ø­Ø³Ø§Ø¨ |
| `users.searchPlaceholder` | search by name or username | Ø¨Ø­Ø« Ø¨Ø§Ù„Ø§Ø³Ù… Ø£Ùˆ Ø§Ø³Ù… Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… |
| `users.passwordHint` | password length hint | ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± ÙŠØ¬Ø¨ Ø£Ù† ØªÙƒÙˆÙ† {0} Ø£Ø­Ø±Ù |
| `users.superAdminNoClinic` | a SuperAdmin has no clinic | Ù…Ø¯ÙŠØ± Ø§Ù„Ù†Ø¸Ø§Ù… ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø© |
| `users.resetPasswordFor` | set a new password for {0} | ØªØ¹ÙŠÙŠÙ† ÙƒÙ„Ù…Ø© Ù…Ø±ÙˆØ± Ø¬Ø¯ÙŠØ¯Ø© Ù„Ù„Ù…Ø³ØªØ®Ø¯Ù… {0} |
| `users.validation.fullNameRequired` | full name is required | Ø§Ù„Ø§Ø³Ù… Ø¨Ø§Ù„ÙƒØ§Ù…Ù„ Ù…Ø·Ù„ÙˆØ¨ |
| `users.validation.usernameLength` | username length range | Ø·ÙˆÙ„ Ø§Ø³Ù… Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… |
| `users.validation.usernameSpaces` | no spaces in username | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠØ­ØªÙˆÙŠ Ø¹Ù„Ù‰ Ù…Ø³Ø§ÙØ§Øª |
| `users.colUsername` / `colClinic` / `colFailed` / `colCreated` / `colActive` / `colLockout` | compact grid headers (User, Clinic, Tries, Created, Status, Lockout) | Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù…ØŒ Ø§Ù„Ø¹ÙŠØ§Ø¯Ø©ØŒ Ù…Ø­Ø§ÙˆÙ„Ø§ØªØŒ Ø£ÙÙ†Ø´Ø¦ ÙÙŠØŒ Ø§Ù„Ø­Ø§Ù„Ø©ØŒ Ù…Ù‚ÙÙ„ Ø­ØªÙ‰ |

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | âœ… **0 errors, 0 warnings** |
| Automated Phase 3 harness (86 checks: first-run setup, lockout, login, clinic CRUD + last-active rule, user CRUD, role scoping, password reset, unlock, audit log, cleanup) | âœ… **86 checks, 0 failures** |
| Screenshot review (12+ PNGs, AR + EN, dialogs and screens) | âœ… layout, RTL mirroring, no clipped buttons, no truncated headers |
| Runtime language switch (no restart) | âœ… every open form flips AR â‡„ EN, navigation moves left/right |
| Logout â†’ login loop | âœ… shell closes, login window re-appears, process stays alive |
| Database left clean | âœ… 1 user (`superadmin`, placeholder), 1 clinic, 0 audit rows, 167 medicines |

### Assumptions made in Phase 3

1. **First-run setup** is required while the seeded SuperAdmin still has the placeholder
   hash **or** when no SuperAdmin row exists at all. The dialog pre-fills the seeded
   username and lets the operator rename it (e.g. `superadmin` â†’ `admin`); when no
   SuperAdmin exists, `admin` is created.
2. **Lockout** counts every failed attempt on an existing username; the counter is only
   reset by a successful login or by an explicit "unlock" action. Lockout messages tell
   the user how many attempts remain.
3. **Doctor scope** is enforced in the BLL, not the UI: a Doctor always gets
   `ClinicID = Session.ClinicID` and `Role = Receptionist`, whatever the form sends.
4. **A deactivated clinic blocks its users** (new `User.ClinicIsActive` join flag) â€” the
   login refuses them with `login.clinicInactive` instead of a generic error.
5. **`ModuleFactory`** maps every `AppModule` to a screen; modules that arrive in later
   phases render `PlaceholderControl`, so navigation is already complete and
   permission-correct.
6. **`MainForm` owns the logout flow** through `LogoutRequested`; `Program.RunLoginLoop()`
   disposes the shell and shows `LoginForm` again (no process restart, no re-login of
   the previous user).
7. **Clinic name on the login screen** is only shown when exactly one active clinic
   exists (`AuthBLL.GetDefaultClinicNameAsync`); with several clinics the field stays
   empty because the user identifies himself by username.
8. **Grid row counts** are shown next to the screen title (`grid.rowsCount`), so the
   toolbars keep a single line at 1024 px width.
9. **Dialog button bars are docked to the bottom** (`UiStyle.CreateDialogButtonBar`) so
   the Save/Cancel buttons can never be clipped, whatever the DPI or window height.
10. **ComboBoxes use `FlatStyle.Standard`**: `FlatStyle.Flat` does not draw the border in
    RTL, which made the Arabic role/clinic selectors look like floating text.
11. **Audit entries are best-effort**: a failing audit insert is logged to the log file
    and never blocks the business action (the action itself already succeeded).
12. **No new NuGet packages** were added in this phase.

### Notes for Phase 4

* Screens are created through `ModuleFactory.Create(module)`; to implement a module,
  replace its `PlaceholderControl` entry â€” no change is needed in `MainForm`.
* Every screen must derive from `BaseUserControl` and override `ApplyLanguage()`;
  `RunSafeAsync(...)` already logs exceptions and shows localized messages.
* All clinical queries must filter by `Session.ClinicID` (never trust a `ClinicID`
  coming from the UI), exactly like `UserDAL.GetAllAsync`.
* `AuditBLL.LogAsync(...)` is the only place that writes to `AuditLog`; add a new
  `Action*` constant instead of a literal string.

---

## Phase 4 â€” Patients module (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `Models/PagedResult.cs` | `PagedResult<T>` â€” one server-side page (items, total count, page number/size, `TotalPages`, `HasPrevious`, `HasNext`). |
| `DAL/PatientDAL.cs` | All `Patients` SQL (paged search, read, phone lookup, insert, update, soft delete) plus the read-only profile queries (visits, prescriptions, files, invoices). Every statement is parameterized and filtered by ClinicID. |
| `BLL/PatientBLL.cs` | Validation, Egyptian phone rule, height/weight ranges, duplicate-phone lookup, clinic scoping, permissions, audit logging, profile summaries, age / BMI helpers. |
| `UI/PatientsControl.cs` | Patients screen: grid with localized headers, 50-row paging, debounced as-you-type search, add/edit/profile/delete, row counter and page bar. |
| `UI/PatientForm.cs` | Add/edit patient dialog: live age and BMI, allergy red warning, inline validation, duplicate-phone confirmation. |
| `UI/PatientProfileForm.cs` | Read-only profile: basic + medical summary, tabs for visits, prescriptions, files and invoices; prescription/file details hidden from roles without the permission. |

### Files modified

| File | Change |
|---|---|
| `Helpers/Localization.cs` | **10** new AR/EN keys (see below). |
| `BLL/AuditBLL.cs` | Added `ActionPatientCreated`, `ActionPatientUpdated`, `ActionPatientDeleted`. |
| `UI/ModuleFactory.cs` | `AppModule.Patients` now creates `PatientsControl` instead of the placeholder. |
| `PROGRESS.md` | This section. |

### Public API created

**`ClinicManagement.DAL.PatientDAL`**

```csharp
static Task<PagedResult<Patient>> GetPageAsync(int clinicId, string? search, int pageNumber, int pageSize);
static Task<Patient?> GetByIdAsync(int clinicId, int patientId);
static Task<List<Patient>> GetByPhoneAsync(int clinicId, string phone, int? excludePatientId = null);
static Task<int>  InsertAsync(Patient patient);
static Task<int>  UpdateAsync(Patient patient);
static Task<int>  SoftDeleteAsync(int clinicId, int patientId);

// Patient profile (read-only summaries)
static Task<List<Appointment>>  GetVisitHistoryAsync(int clinicId, int patientId, int take = 100);
static Task<List<Prescription>> GetPrescriptionHistoryAsync(int clinicId, int patientId, int take = 100);
static Task<List<PatientFile>>  GetFilesAsync(int clinicId, int patientId, int take = 100);
static Task<List<Invoice>>      GetInvoicesAsync(int clinicId, int patientId, int take = 100);
```

**`ClinicManagement.BLL.PatientBLL`**

```csharp
const int PageSize = 50;                 // rows per grid page (server-side paging)
const int MaxNameLength = 150;
const int MaxAddressLength = 255;
const decimal MinHeightCm = 30m;  const decimal MaxHeightCm = 250m;
const decimal MinWeightKg = 1m;   const decimal MaxWeightKg = 300m;
const int MaxAgeYears = 120;

static Task<ServiceResult<PagedResult<Patient>>> GetPageAsync(string? search, int pageNumber);
static Task<ServiceResult<Patient>> GetByIdAsync(int patientId);
static Task<ServiceResult<List<Patient>>> FindByPhoneAsync(string? phone, int? excludePatientId = null);
static Task<ServiceResult<Patient>> CreateAsync(Patient patient);
static Task<ServiceResult> UpdateAsync(Patient patient);
static Task<ServiceResult> DeleteAsync(int patientId);          // soft delete, Doctor only

static Task<ServiceResult<List<Appointment>>>  GetVisitHistoryAsync(int patientId);
static Task<ServiceResult<List<Prescription>>> GetPrescriptionHistoryAsync(int patientId);
static Task<ServiceResult<List<PatientFile>>>  GetFilesAsync(int patientId);
static Task<ServiceResult<List<Invoice>>>      GetInvoicesAsync(int patientId);

static ServiceResult Validate(Patient patient);
static bool IsValidEgyptianPhone(string? phone);          // ^01[0-9]{9}$
static int  CalculateAge(DateTime dateOfBirth);
static decimal? CalculateBmi(decimal? heightCm, decimal? weightKg);
```

**`ClinicManagement.Models.PagedResult<T>`**

```csharp
List<T> Items { get; init; }
int TotalCount { get; init; }
int PageNumber { get; init; }
int PageSize { get; init; }
int TotalPages { get; }
bool HasPrevious { get; }
bool HasNext { get; }
```

**`ClinicManagement.UI`**

```csharp
sealed class PatientsControl : BaseUserControl      // TitleKey = "patients.title"
sealed class PatientForm : Form                     // PatientForm(Patient? patient), Patient SavedPatient
sealed class PatientProfileForm : Form              // PatientProfileForm(Patient patient)
```

### Behaviour implemented

* **Paging** â€” SQL Server `OFFSET / FETCH NEXT`, 50 rows per page; the grid only receives
  one page. Page bar: First / Previous / Page X of Y / Next / Last plus total row count.
* **Debounced search** â€” `System.Windows.Forms.Timer` (350 ms) on `TextChanged`; `Enter`
  searches immediately; the term is sent as a parameterized `@Search = '%term%'` against
  `FullName` and `Phone` (injection-safe, verified with `' OR 1=1 --`).
* **Add / edit** â€” full patient fields; age recalculated live from the date of birth;
  BMI recalculated live while height/weight are typed; the allergy field turns light red
  and a bold red "ALLERGY WARNING" label appears as soon as it contains text.
* **Validation** â€” required full name / DOB / gender; DOB not in the future and not
  older than 120 years; Egyptian phone `01xxxxxxxxx` when a phone is entered; height
  30â€“250 cm; weight 1â€“300 kg; address â‰¤ 255 / name â‰¤ 150.
* **Duplicate phone** â€” `FindByPhoneAsync` lists the patients of the same clinic with
  that phone; the dialog asks for confirmation (it is a warning, not a hard block).
* **Soft delete** â€” `IsDeleted = 1`; `PatientsDelete` is only granted to Doctor /
  SuperAdmin, the Receptionist does not even see the Delete button; BLL re-checks.
* **Audit log** â€” PatientCreated / PatientUpdated / PatientDeleted written through
  `AuditBLL.LogAsync` (best effort, never blocks the save).
* **Clinic scoping** â€” the clinic always comes from `Session.ClinicID`; the DAL puts
  `ClinicID = @ClinicID` in every SELECT / UPDATE / soft delete. A cross-clinic read was
  verified to return `notFound`.
* **Profile** â€” basic + medical summary (allergies highlighted in red) and read-only
  tabs for visits, prescriptions, files and invoices. Prescriptions require
  `PrescriptionsView`, files require `PatientFilesView`; a Receptionist sees a localized
  explanatory label instead of the data (verified).
* **SuperAdmin (no clinic)** â€” the screen shows `patients.noClinic` and disables the
  CRUD/search controls instead of showing an empty grid.
* **Reload safety** â€” every load increments a `_loadVersion` counter; a response is only
  applied when its version is still the latest, so fast typing / rapid paging can never
  overwrite newer results with stale ones. A change made while a load is running sets
  `_pendingReload`, which triggers one fresh load afterwards (no lost refresh after a
  save or delete).

### Localization keys added (10 keys â†’ **569** total)

| Key | English | Arabic |
|---|---|---|
| `patients.ageYears` | {0} years | {0} Ø³Ù†Ø© |
| `patients.noClinic` | account not attached to a clinic; sign in as a clinic user | Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©â€¦ |
| `patients.validation.genderRequired` | Please select a gender. | ÙŠØ±Ø¬Ù‰ Ø§Ø®ØªÙŠØ§Ø± Ø§Ù„Ù†ÙˆØ¹. |
| `patients.validation.dobTooOld` | Date of birth is not realistic (older than {0} years). | ØªØ§Ø±ÙŠØ® Ø§Ù„Ù…ÙŠÙ„Ø§Ø¯ ØºÙŠØ± ÙˆØ§Ù‚Ø¹ÙŠâ€¦ |
| `patients.duplicatePhoneConfirm` | Another patient already uses this phone: {0}. Save anyway? | ÙŠÙˆØ¬Ø¯ Ù…Ø±ÙŠØ¶ Ø¢Ø®Ø± Ø¨Ù†ÙØ³ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ: {0}â€¦ |
| `patients.profileTitle` | Patient Profile: {0} | Ù…Ù„Ù Ø§Ù„Ù…Ø±ÙŠØ¶: {0} |
| `patients.prescriptionsHidden` | Prescription details are not available for your role. | ØªÙØ§ØµÙŠÙ„ Ø§Ù„Ø±ÙˆØ´ØªØ§Øª ØºÙŠØ± Ù…ØªØ§Ø­Ø© Ù„ØµÙ„Ø§Ø­ÙŠØªÙƒ. |
| `patients.filesHidden` | Patient files are not available for your role. | Ù…Ù„ÙØ§Øª Ø§Ù„Ù…Ø±ÙŠØ¶ ØºÙŠØ± Ù…ØªØ§Ø­Ø© Ù„ØµÙ„Ø§Ø­ÙŠØªÙƒ. |
| `patients.pageSizeHint` | 50 patients per page | 50 Ù…Ø±ÙŠØ¶Ø§Ù‹ ÙÙŠ Ø§Ù„ØµÙØ­Ø© |
| `patients.bmiNone` | Not calculated | ØºÙŠØ± Ù…Ø­Ø³ÙˆØ¨ |

All other texts reuse existing keys (`patients.*`, `common.*`, `grid.*`, `appointments.*`,
`prescriptions.*`, `files.*`, `billing.*`, `validation.*`).

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | âœ… **0 errors, 0 warnings** |
| Functional harness against the real database (41 checks: paging, parameterized search, validation, create, duplicate phone, name/phone search, update, BMI/age, profile rows, role restrictions, clinic isolation, soft delete, audit, cleanup) | âœ… **41 checks, 0 failures** |
| UI smoke check (construct `PatientsControl`, `PatientForm`, `PatientProfileForm` in English **and** Arabic on an STA thread) | âœ… no exception |
| Receptionist restrictions | âœ… prescription history denied, files denied, soft delete denied |
| Clinic isolation | âœ… reading a patient with another ClinicID returns `notFound` |
| Database after the checks | âœ… 0 patients, 0 appointments, 0 invoices, 0 patient audit rows (test data removed) |

### Assumptions made in Phase 4

1. **Phone is optional** at the database level, so the form validates it only when it is
   entered. When present it must match `01[0-9]{9}` (11 digits). A duplicate phone is a
   **warning with confirmation**, not a hard unique constraint (the schema has none).
2. **Soft delete follows the existing permission matrix**: `PatientsDelete` belongs to
   Doctor (and SuperAdmin, who has every permission by design). A Receptionist cannot
   delete and does not see the Delete button; the BLL enforces the rule anyway.
3. **A SuperAdmin has no clinic** (`ClinicID = NULL`), so the Patients screen cannot
   show clinical data: it displays `patients.noClinic` and disables the controls.
4. **Page size is fixed at 50** (`PatientBLL.PageSize`); `PagedResult<T>` makes it easy to
   change or to expose a page-size selector later.
5. **Search is a simple `LIKE '%term%'`** on `FullName` / `Phone`; phone search is exact
   in the duplicate check but partial in the grid search. No full-text index is used.
6. **Date of birth** is limited to today âˆ’ 120 years â€¦ today (DateTimePicker range plus
   BLL check); the age shown is always recomputed from the date, never stored.
7. **BMI** is `weight / heightÂ²`, rounded to one decimal, and is calculated in two
   places (the model property and `PatientBLL.CalculateBmi`) with the same formula.
8. **Height / weight are optional**; when provided they must be 30â€“250 cm / 1â€“300 kg.
   Values are rounded to one decimal before saving (`DECIMAL(5,1)`).
9. **The profile is read-only** â€” visiting / editing prescriptions, files and invoices
   happens in their own modules (later phases). The profile only shows summaries.
10. **Prescriptions / files** require `PrescriptionsView` / `PatientFilesView`; without
    them the tab shows a localized explanation. Visits require `AppointmentsView` and
    invoices require `BillingView` (both roles have them).
11. **Audit details** store the patient name and ID in `AuditLog.Details`
    (`TableName = 'Patients'`, `RecordID = PatientID`).
12. **No new NuGet packages** and no schema changes were required in this phase.

### Notes for Phase 5

* `PagedResult<T>` + `PatientDAL.GetPageAsync` is the reference pattern for the other
  paged grids (appointments, invoices, medicinesâ€¦).
* Reuse `PatientBLL.FindByPhoneAsync` for the quick "find patient by phone" flow of the
  reception desk.
* `AuditBLL.ActionPatient*` constants are ready; add new `Action*` constants for other
  tables instead of literal strings.
* The profile queries already return `Appointment`, `Prescription`, `PatientFile` and
  `Invoice` models â€” later screens can reuse them or add their own paged variants.

---

## Phase 5 â€” Appointments + Daily Queue (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `DAL/AppointmentDAL.cs` | All `Appointments` SQL: paged filtered read, daily queue (time order), read by id, double-booking check, insert, update, status update. Every statement is parameterized and filtered by `ClinicID`; patient / doctor names come from joins. |
| `BLL/AppointmentBLL.cs` | Validation (required fields, date range, visit type, text limits), patient / doctor clinic checks, double-booking rule, status transition matrix, permissions, audit logging, doctor list, patient picker search. |
| `UI/AppointmentsControl.cs` | Schedule screen: grid with 50-row server-side paging, filters (date, doctor, status), debounced patient search, add/edit, check-in / complete / no-show / cancel, "Create Invoice" hook, row colors by status. |
| `UI/DailyQueueControl.cs` | Daily queue: today's appointments in time order with row number, doctor filter, check-in, complete / no-show / cancel, invoice hook, row colors. |
| `UI/AppointmentForm.cs` | Add/edit dialog: patient search picker, doctor combo, date + 15-minute time slots, visit type, exam type, notes, inline localized errors. |
| `UI/AppointmentVisuals.cs` | Shared status colors of the appointment grids (Booked / CheckedIn / Completed / Cancelled / NoShow). |

### Files modified

| File | Change |
|---|---|
| `Models/Appointment.cs` | Added `PatientPhone` (join-only) and the status helpers `IsBooked`, `IsCheckedIn`, `IsCompleted`, `IsCancelled`, `IsNoShow`, `IsTerminal`. No existing member renamed. |
| `DAL/UserDAL.cs` | Added `GetDoctorsAsync(int clinicId, bool includeInactive = false)` (active doctors of one clinic, ordered by full name). |
| `BLL/AuditBLL.cs` | Added `ActionAppointmentCreated`, `ActionAppointmentUpdated`, `ActionAppointmentStatusChanged`. |
| `Helpers/Localization.cs` | **40** new AR/EN keys (see below). |
| `UI/ModuleFactory.cs` | `AppModule.Appointments` â†’ `AppointmentsControl`, `AppModule.DailyQueue` â†’ `DailyQueueControl` (placeholders removed). |
| `PROGRESS.md` | This section. |

### Public API created

**`ClinicManagement.DAL.AppointmentDAL`**

```csharp
static Task<PagedResult<Appointment>> GetPageAsync(
    int clinicId, DateTime? date, int? doctorId, string? status,
    string? search, int pageNumber, int pageSize);

static Task<List<Appointment>> GetQueueAsync(int clinicId, DateTime date, int? doctorId);
static Task<Appointment?> GetByIdAsync(int clinicId, int appointmentId);

// Double booking: same doctor, exact same minute, status <> 'Cancelled'.
static Task<bool> ExistsAtAsync(int clinicId, int doctorId, DateTime appointmentDate,
                                int? excludeAppointmentId = null);

static Task<int> InsertAsync(Appointment appointment);
static Task<int> UpdateAsync(Appointment appointment);
static Task<int> UpdateStatusAsync(int clinicId, int appointmentId, string status);
```

**`ClinicManagement.BLL.AppointmentBLL`**

```csharp
const int PageSize = 50;               // rows per grid page
const int MaxExamTypeLength = 100;
const int MaxNotesLength = 2000;
const int MaxFutureDays = 365;
const int SlotMinutes = 15;            // time picker step
const int PatientSearchTake = 20;      // quick patient search results

static Task<ServiceResult<PagedResult<Appointment>>> GetPageAsync(
    DateTime? date, int? doctorId, string? status, string? search, int pageNumber);

static Task<ServiceResult<List<Appointment>>> GetDailyQueueAsync(DateTime date, int? doctorId);
static Task<ServiceResult<Appointment>> GetByIdAsync(int appointmentId);
static Task<ServiceResult<List<User>>>    GetDoctorsAsync();
static Task<ServiceResult<List<Patient>>> SearchPatientsAsync(string? search);

static Task<ServiceResult<Appointment>> CreateAsync(Appointment appointment);   // always starts Booked
static Task<ServiceResult>              UpdateAsync(Appointment appointment);
static Task<ServiceResult>              ChangeStatusAsync(int appointmentId, string status);
static Task<ServiceResult>              CheckInAsync(int appointmentId);        // QueueCheckIn

static ServiceResult Validate(Appointment appointment, DateTime? originalDate = null);
static bool IsValidStatus(string? status);
static string CanonicalStatus(string status);
static bool IsValidVisitType(string? visitType);
static bool CanTransition(string? fromStatus, string? toStatus);
static IReadOnlyList<string> GetAllowedStatuses(string? fromStatus);
```

**`ClinicManagement.Models.Appointment`** (additions only)

```csharp
string? PatientPhone { get; set; }   // filled by the join on Patients
bool IsBooked { get; }
bool IsCheckedIn { get; }
bool IsCompleted { get; }
bool IsCancelled { get; }
bool IsNoShow { get; }
bool IsTerminal { get; }             // Completed || Cancelled
```

**`ClinicManagement.UI`**

```csharp
sealed class AppointmentsControl : BaseUserControl   // TitleKey = "appointments.title"
sealed class DailyQueueControl  : BaseUserControl   // TitleKey = "queue.title"
sealed class AppointmentForm : Form                  // AppointmentForm(Appointment? appointment, Patient? preselectedPatient = null)
                                                     // public Appointment? SavedAppointment { get; }
internal static class AppointmentVisuals             // RowBackColor / RowForeColor
```

### Behaviour implemented

* **Schedule an appointment** â€” patient is picked through a search box (name / phone,
  parameterized `LIKE`, first 20 matches of the clinic, list loaded on open so the
  reception desk can pick immediately), doctor from the active doctors of the clinic,
  separate date + 15-minute time picker, visit type (New / FollowUp), exam type (â‰¤ 100)
  and notes (â‰¤ 2000). A new appointment always starts as **Booked**.
* **No double booking** â€” `ExistsAtAsync` refuses a second **non-cancelled** appointment
  of the same doctor at the **exact same minute** (`DATETIME2(0)`); the edited
  appointment is excluded from its own check. Two doctors can share a time slot.
  Message: `appointments.duplicateSlot`.
* **Date rules** â€” the date cannot be in the past and cannot be more than 365 days
  ahead. When editing, the appointment may keep its original past day (only *moving* it
  to a past date is refused), so historical appointments stay editable if not final.
* **Status workflow** â€” `Booked â†’ CheckedIn / Cancelled / NoShow`,
  `CheckedIn â†’ Completed / Cancelled / NoShow`, `NoShow â†’ Booked` (correcting a
  mistake); `Completed` and `Cancelled` are final. The UI enables only the buttons
  allowed by `CanTransition`, and the BLL re-checks every transition.
* **Editing** â€” Completed / Cancelled appointments are not editable
  (`appointments.notEditable`); the status is never changed through the edit dialog
  (only through the status buttons). The form validates before saving and the BLL
  validates again.
* **Daily queue** â€” today's appointments ordered by `AppointmentDate ASC`, with a row
  number (`#`), doctor filter and all statuses visible. **Check In** marks the patient
  arrived (`QueueCheckIn`), then offers the invoice dialog; Phase 6 plugs the real
  invoice form into that hook (until then a localized explanation is shown).
* **Filters** â€” date (DateTimePicker with a checkbox; unchecked = all dates), "Today"
  button, doctor filter ("All doctors"), status filter ("All statuses") and a debounced
  patient search (name / phone). Filters are applied server-side.
* **Grid** â€” maroon header, alternating rows, read-only, full-row selection, no row
  resizing; rows are color-coded by status: Booked = default (white / alternating),
  CheckedIn = light yellow, Completed = light green, Cancelled = light gray + muted
  text, NoShow = light red. Selection keeps the maroon color. The date column is
  localized and the time column shows `HH:mm`.
* **Paging** â€” `OFFSET / FETCH NEXT`, 50 rows per page, First / Previous / Page X of Y /
  Next / Last, total row counter, `appointments.pageSizeHint`.
* **Permissions** â€” the existing matrix is reused: `AppointmentsView` / `AppointmentsManage`
  for the schedule, `QueueView` / `QueueCheckIn` for the queue (Doctor and Receptionist
  both have them). `BillingCreate` controls the "Create Invoice" hook visibility.
  The BLL re-checks every permission; the UI calls `DenyAccess()`.
* **Clinic scoping** â€” `Session.ClinicID` only (never the UI). The DAL puts
  `ClinicID = @ClinicID` in every SELECT / UPDATE / status update. A SuperAdmin
  (`ClinicID = NULL`) sees `appointments.noClinic` and disabled controls.
* **Audit log** â€” AppointmentCreated / AppointmentUpdated / AppointmentStatusChanged
  written through `AuditBLL.LogAsync` (`TableName = 'Appointments'`, `RecordID = AppointmentID`,
  best effort).
* **Reload safety** â€” `_loadVersion` counter + `_pendingReload`, same pattern as the
  Patients screen, so stale responses never overwrite newer ones and no refresh is lost
  after a save / status change.
* **Runtime language switch** â€” every text comes from `Localization`; both screens
  rebuild their filter combos (keeping the selection) and refresh the grid when the
  language changes; `Localization.ApplyRtl` flips the layout and the Arabic side
  navigation puts the screens in RTL.

### Localization keys added (40 keys â†’ **609** total)

| Key | English | Arabic |
|---|---|---|
| `appointments.searchPlaceholder` | Search by patient name or phone... | Ø§Ø¨Ø­Ø« Ø¨Ø§Ø³Ù… Ø§Ù„Ù…Ø±ÙŠØ¶ Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ... |
| `appointments.filterAllDoctors` | All doctors | ÙƒÙ„ Ø§Ù„Ø£Ø·Ø¨Ø§Ø¡ |
| `appointments.filterAllStatuses` | All statuses | ÙƒÙ„ Ø§Ù„Ø­Ø§Ù„Ø§Øª |
| `appointments.allDates` | All dates | ÙƒÙ„ Ø§Ù„ØªÙˆØ§Ø±ÙŠØ® |
| `appointments.dateFilterHint` | Clear the date checkbox to show all days. | Ø£Ø²Ù„ ØªØ­Ø¯ÙŠØ¯ Ù…Ø±Ø¨Ø¹ Ø§Ù„ØªØ§Ø±ÙŠØ® Ù„Ø¹Ø±Ø¶ ÙƒÙ„ Ø§Ù„Ø£ÙŠØ§Ù…. |
| `appointments.pageSizeHint` | 50 appointments per page | 50 Ù…ÙˆØ¹Ø¯Ø§Ù‹ ÙÙŠ Ø§Ù„ØµÙØ­Ø© |
| `appointments.noClinic` | Account not attached to a clinicâ€¦ | Ù‡Ø°Ø§ Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©â€¦ |
| `appointments.time` | Time | Ø§Ù„ÙˆÙ‚Øª |
| `appointments.patientPhone` | Phone | Ø§Ù„Ù‡Ø§ØªÙ |
| `appointments.selectPatient` | Select a patient | Ø§Ø®ØªØ± Ù…Ø±ÙŠØ¶Ø§Ù‹ |
| `appointments.patientSearchHint` | Type a name or a phone number, then press Enter. | Ø§ÙƒØªØ¨ Ø§Ù„Ø§Ø³Ù… Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ Ø«Ù… Ø§Ø¶ØºØ· Enter. |
| `appointments.selectedPatient` | Selected patient: {0} | Ø§Ù„Ù…Ø±ÙŠØ¶ Ø§Ù„Ù…Ø®ØªØ§Ø±: {0} |
| `appointments.noPatientSelected` | No patient selected yet. | Ù„Ù… ÙŠØªÙ… Ø§Ø®ØªÙŠØ§Ø± Ù…Ø±ÙŠØ¶ Ø¨Ø¹Ø¯. |
| `appointments.choose` | Choose | Ø§Ø®ØªÙŠØ§Ø± |
| `appointments.checkInConfirm` | Mark {0} as arrived? | Ù‡Ù„ ØªØ±ÙŠØ¯ ØªØ³Ø¬ÙŠÙ„ Ø­Ø¶ÙˆØ± {0}ØŸ |
| `appointments.completeConfirm` | Complete the visit of {0}? | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø¥Ù†Ù‡Ø§Ø¡ Ø²ÙŠØ§Ø±Ø© {0}ØŸ |
| `appointments.noShowConfirm` | Mark {0} as no-show? | Ù‡Ù„ ØªØ±ÙŠØ¯ ØªØ³Ø¬ÙŠÙ„ Ø¹Ø¯Ù… Ø­Ø¶ÙˆØ± {0}ØŸ |
| `appointments.checkInSuccess` | Patient marked as arrived. | ØªÙ… ØªØ³Ø¬ÙŠÙ„ Ø­Ø¶ÙˆØ± Ø§Ù„Ù…Ø±ÙŠØ¶. |
| `appointments.completedSuccess` | Visit completed. | ØªÙ… Ø¥Ù†Ù‡Ø§Ø¡ Ø§Ù„Ø²ÙŠØ§Ø±Ø©. |
| `appointments.noShowSuccess` | Marked as no-show. | ØªÙ… ØªØ³Ø¬ÙŠÙ„ Ø¹Ø¯Ù… Ø§Ù„Ø­Ø¶ÙˆØ±. |
| `appointments.statusChanged` | Appointment status updated. | ØªÙ… ØªØ­Ø¯ÙŠØ« Ø­Ø§Ù„Ø© Ø§Ù„Ù…ÙˆØ¹Ø¯. |
| `appointments.invalidTransition` | This status change is not allowed from the current status. | Ù„Ø§ ÙŠÙ…ÙƒÙ† ØªØºÙŠÙŠØ± Ø§Ù„Ø­Ø§Ù„Ø© Ø¥Ù„Ù‰ Ù‡Ø°Ù‡ Ø§Ù„Ù‚ÙŠÙ…Ø© Ù…Ù† Ø§Ù„Ø­Ø§Ù„Ø© Ø§Ù„Ø­Ø§Ù„ÙŠØ©. |
| `appointments.validation.invalidStatus` | Unknown appointment status. | Ø­Ø§Ù„Ø© Ø§Ù„Ù…ÙˆØ¹Ø¯ ØºÙŠØ± Ù…Ø¹Ø±ÙˆÙØ©. |
| `appointments.validation.pastDate` | The appointment date cannot be in the past. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠÙƒÙˆÙ† Ù…ÙˆØ¹Ø¯ Ø§Ù„Ø­Ø¬Ø² ÙÙŠ Ø§Ù„Ù…Ø§Ø¶ÙŠ. |
| `appointments.validation.dateTooFar` | Date cannot be more than {0} days ahead. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠÙƒÙˆÙ† Ø§Ù„Ù…ÙˆØ¹Ø¯ Ø£Ø¨Ø¹Ø¯ Ù…Ù† {0} ÙŠÙˆÙ…Ø§Ù‹. |
| `appointments.validation.visitTypeRequired` | Please select a visit type. | ÙŠØ±Ø¬Ù‰ Ø§Ø®ØªÙŠØ§Ø± Ù†ÙˆØ¹ Ø§Ù„Ø²ÙŠØ§Ø±Ø©. |
| `appointments.validation.patientNotFound` | Selected patient not found in this clinic. | Ø§Ù„Ù…Ø±ÙŠØ¶ Ø§Ù„Ù…Ø®ØªØ§Ø± ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯ ÙÙŠ Ù‡Ø°Ù‡ Ø§Ù„Ø¹ÙŠØ§Ø¯Ø©. |
| `appointments.validation.doctorInvalid` | Selected doctor is not an active doctor of this clinic. | Ø§Ù„Ø·Ø¨ÙŠØ¨ Ø§Ù„Ù…Ø®ØªØ§Ø± ØºÙŠØ± Ù†Ø´Ø· Ø£Ùˆ Ù„Ø§ ÙŠÙ†ØªÙ…ÙŠ Ù„Ù‡Ø°Ù‡ Ø§Ù„Ø¹ÙŠØ§Ø¯Ø©. |
| `appointments.notEditable` | Completed or cancelled appointments cannot be edited. | Ù„Ø§ ÙŠÙ…ÙƒÙ† ØªØ¹Ø¯ÙŠÙ„ Ø§Ù„Ù…ÙˆØ§Ø¹ÙŠØ¯ Ø§Ù„Ù…ÙƒØªÙ…Ù„Ø© Ø£Ùˆ Ø§Ù„Ù…Ù„ØºØ§Ø©. |
| `appointments.noDoctors` | No active doctors in this clinic. | Ù„Ø§ ÙŠÙˆØ¬Ø¯ Ø£Ø·Ø¨Ø§Ø¡ Ù†Ø´Ø·ÙˆÙ† ÙÙŠ Ù‡Ø°Ù‡ Ø§Ù„Ø¹ÙŠØ§Ø¯Ø©. |
| `appointments.examTypePlaceholder` | e.g. Blood test | Ù…Ø«Ø§Ù„: ØªØ­Ù„ÙŠÙ„ Ø¯Ù… |
| `appointments.createInvoice` | Create Invoice | Ø¥Ù†Ø´Ø§Ø¡ ÙØ§ØªÙˆØ±Ø© |
| `appointments.checkInFirst` | Check the patient in before creating an invoice. | Ø³Ø¬Ù‘Ù„ Ø­Ø¶ÙˆØ± Ø§Ù„Ù…Ø±ÙŠØ¶ Ù‚Ø¨Ù„ Ø¥Ù†Ø´Ø§Ø¡ Ø§Ù„ÙØ§ØªÙˆØ±Ø©. |
| `appointments.openInvoiceNow` | Patient arrived. Open the invoice for {0} now? | Ø­Ø¶Ø± Ø§Ù„Ù…Ø±ÙŠØ¶. Ù‡Ù„ ØªØ±ÙŠØ¯ ÙØªØ­ ÙØ§ØªÙˆØ±Ø© {0} Ø§Ù„Ø¢Ù†ØŸ |
| `appointments.invoiceNotConnected` | Invoice dialog is connected in the next phase (Billing)â€¦ | ÙŠØªÙ… Ø±Ø¨Ø· Ø´Ø§Ø´Ø© Ø§Ù„ÙØ§ØªÙˆØ±Ø© ÙÙŠ Ø§Ù„Ù…Ø±Ø­Ù„Ø© Ø§Ù„ØªØ§Ù„ÙŠØ© (Ø§Ù„ÙÙˆØ§ØªÙŠØ±)â€¦ |
| `appointments.invoiceHint` | Invoices are created from the Billing module. | ØªÙÙ†Ø´Ø£ Ø§Ù„ÙÙˆØ§ØªÙŠØ± Ù…Ù† Ù‚Ø³Ù… Ø§Ù„ÙÙˆØ§ØªÙŠØ±. |
| `appointments.editStatusHint` | Use the status buttons to change the appointment status. | Ø§Ø³ØªØ®Ø¯Ù… Ø£Ø²Ø±Ø§Ø± Ø§Ù„Ø­Ø§Ù„Ø© Ù„ØªØºÙŠÙŠØ± Ø­Ø§Ù„Ø© Ø§Ù„Ù…ÙˆØ¹Ø¯. |
| `appointments.queuePosition` | # | # |
| `appointments.queueToday` | Today's appointments: {0} | Ù…ÙˆØ§Ø¹ÙŠØ¯ Ø§Ù„ÙŠÙˆÙ…: {0} |
| `appointments.queueFor` | Queue of {0} | Ø·Ø§Ø¨ÙˆØ± {0} |

All other texts reuse existing keys (`appointments.*`, `queue.*`, `common.*`, `grid.*`,
`msg.*`, `validation.*`). A few of the new keys are reserved for hints
(`allDates`, `selectPatient`, `patientSearchHint`, `choose`, `invoiceHint`,
`editStatusHint`, `queueFor`) and are not all visible in the current layout.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | âœ… **0 errors, 0 warnings** |
| Functional harness against the real database (**34 checks**: validation, create, join names, double booking, same time for another doctor, date / doctor / status / search filters, queue ordering + doctor filter, doctor list, patient picker, check-in, complete, invalid transition, invalid status value, transition matrix, completed not editable, edit time + notes, double booking after edit, cross-clinic read, cross-clinic create, receptionist schedule + cancel, cleanup, UI construction EN/AR) | âœ… **34 checks, 0 failures** |
| UI smoke check (construct `AppointmentsControl`, `DailyQueueControl`, `AppointmentForm` in English **and** Arabic on an STA thread) | âœ… no exception |
| Localization dictionary | âœ… 609 keys, **0 duplicates** |
| Clinic isolation | âœ… reading / creating with another `ClinicID` returns `notFound` / `patientNotFound` |
| Receptionist | âœ… can schedule and cancel through the BLL (the existing matrix already grants the appointment + queue permissions) |
| Database after the checks | âœ… 1 clinic, 1 user, 0 patients, 0 appointments, 0 audit rows, 167 medicines (all test data removed) |

### Assumptions made in Phase 5

1. **Time slots** â€” the dialog offers 15-minute slots from **08:00 to 21:45**
   (`AppointmentBLL.SlotMinutes`); a time already stored outside the grid (e.g. imported
   data) is kept selectable when editing. No slot is reserved by the database; the
   double-booking rule only compares the exact stored minute.
2. **Double booking** is defined as "same doctor + same minute + status â‰  Cancelled".
   Overlapping durations are not modelled (the schema has no duration column).
   Cancelled appointments free the slot.
3. **Past dates** are refused when creating, and when *moving* an appointment to a past
   day; the original day of an old appointment is accepted so historical records can
   still be corrected (if not Completed / Cancelled).
4. **Create always sets `Status = Booked`**, whatever the caller passes; the status then
   only changes through `ChangeStatusAsync` / `CheckInAsync`.
5. **Completed and Cancelled are final** â€” no edit, no further status change. `NoShow`
   can be reverted to `Booked` to correct a mistake.
6. **Doctor default** â€” when a Doctor schedules a new appointment, the doctor combo
   starts on that doctor (a doctor may still book for a colleague); a Receptionist gets
   the first active doctor.
7. **Delete is not part of this phase** â€” appointments are cancelled / marked no-show,
   never physically deleted (keeps the history and the audit trail).
8. **Soft-deleted patients** â€” existing appointments keep showing the patient name
   (history is preserved); new bookings can only select non-deleted patients because the
   picker uses `PatientDAL.GetPageAsync`.
9. **Invoice hook** â€” after a successful check-in the UI asks `appointments.openInvoiceNow`;
   until Phase 6 the answer shows `appointments.invoiceNotConnected`. The "Create Invoice"
   button is visible with `BillingCreate` and enabled for CheckedIn / Completed rows only.
   Phase 6 should replace that `ShowInfo` with the real invoice dialog.
10. **SuperAdmin** (`ClinicID = NULL`) cannot use the module: both screens show
    `appointments.noClinic` and disable the controls.
11. **Audit details** store the patient / doctor names and the appointment time;
    `TableName = 'Appointments'`, `RecordID = AppointmentID`.
12. **No new NuGet packages and no schema changes** â€” the Phase 1 `Appointments` table,
    `DATETIME2(0)` precision and `CK_Appointments_*` constraints were used as they are.

### Notes for Phase 6 (Billing)

* **Invoice hook** â€” in `AppointmentsControl.OnCheckInClick` and
  `DailyQueueControl.OnCheckInClick` the `offerInvoice` block is the single place to
  open the invoice form (replace `ShowInfo(L.T("appointments.invoiceNotConnected"))`).
  Both screens keep the "Create Invoice" button for CheckedIn / Completed rows.
* **Queue number** â€” `dbo.DailyQueueCounter` is still unused; when the invoice is
  created the queue number should be taken from it (per clinic + date), not from the
  row index shown in the queue grid.
* **Billing data** â€” `PatientDAL.GetInvoicesAsync` / `GetVisitHistoryAsync` already
  return the related models, so the invoice dialog can show the visit that triggered it.
* **Audit** â€” add `ActionInvoiceCreated` / `ActionPaymentCollected` style constants in
  `AuditBLL` (never literal strings).
* **Patterns to reuse** â€” `AppointmentsControl` shows the full recipe for a paged,
  filtered, localized grid with status actions; `AppointmentBLL.CanTransition` is the
  reference for any state machine (e.g. invoice cancellation rules).
* The temporary verification harness lived outside the solution
  (`%TEMP%\opencode\phase5check`) and is not part of the project; only the product files
  above were added to `D:\Clinic management system`.

---

## Phase 6 - Billing module (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `DAL/InvoiceDAL.cs` | All invoice SQL: paged / filtered read, read by id, read by appointment, existence check, creation through `dbo.usp_CreateInvoice`, payment and cancellation UPDATEs. Every statement is parameterized and scoped by `ClinicID`. |
| `BLL/InvoiceBLL.cs` | Billing rules: permissions, clinic from the session, validation, duplicate-appointment check, payment status rules, cancellation, audit logging. |
| `UI/BillingControl.cs` | Billing screen: paged grid, queue-date / status / method / patient filters, create / pay / cancel / print actions. |
| `UI/InvoiceForm.cs` | "Create invoice" dialog (patient picker or fixed patient, live totals, queue number shown after save). |
| `UI/PaymentForm.cs` | "Pay remaining balance" dialog (amount capped to the remaining balance). |
| `UI/CancelInvoiceForm.cs` | "Cancel invoice" dialog (mandatory reason, invoice kept). |
| `UI/InvoicePrinter.cs` | A4 + 80 mm rendering, print previews and direct printing. |
| `UI/InvoiceVisuals.cs` | Row colours of the invoices grid by payment status. |
| `UI/InvoiceWorkflow.cs` | Shared invoice hook of the appointments / daily queue screens (find-or-create + preview). |

### Files modified

| File | Change |
|---|---|
| `BLL/AuditBLL.cs` | Added `ActionInvoiceCreated`, `ActionInvoicePaymentCollected`, `ActionInvoiceCancelled`. |
| `Helpers/Localization.cs` | Added 27 `billing.*` keys (Arabic + English); now **636 keys**. |
| `UI/ModuleFactory.cs` | `AppModule.Billing` now returns `new BillingControl()` instead of the placeholder. |
| `UI/AppointmentsControl.cs` | Check-in hook and "Create Invoice" button now open `InvoiceForm` through `InvoiceWorkflow` (existing invoice is shown, never duplicated) and offer the A4 preview. |
| `UI/DailyQueueControl.cs` | Same invoice hook for the daily queue. |
| `UI/BaseUserControl.cs` | `ShowError` no longer tries to open a message box on a disposed control (an async load can finish after the screen is closed). |
| `UI/InvoicePrinter.cs` | The creator line now uses the existing `common.createdBy` key. |

### Public API created

`ClinicManagement.DAL.InvoiceDAL`

```csharp
Task<PagedResult<Invoice>> GetPageAsync(int clinicId, DateTime? dateFrom, DateTime? dateTo,
    string? status, string? method, string? search, int pageNumber, int pageSize)
Task<Invoice?> GetByIdAsync(int clinicId, int invoiceId)
Task<Invoice?> GetByAppointmentAsync(int clinicId, int appointmentId)
Task<bool> ExistsForAppointmentAsync(int clinicId, int appointmentId)
Task<(int InvoiceId, int DailyQueueNumber)> CreateAsync(int clinicId, int patientId,
    int? appointmentId, DateTime? queueDate, decimal examFee, decimal discount,
    decimal amountPaid, string paymentMethod, int createdBy)
Task<int> CollectPaymentAsync(int clinicId, int invoiceId, decimal amount, string paymentMethod)
Task<int> CancelAsync(int clinicId, int invoiceId, string cancelReason)
```

`ClinicManagement.BLL.InvoiceBLL`

```csharp
const int PageSize = 50;
const int MaxCancelReasonLength = 255;
const decimal MaxExamFee = 1_000_000m;
const int PatientSearchTake = 20;

Task<ServiceResult<PagedResult<Invoice>>> GetPageAsync(DateTime? dateFrom, DateTime? dateTo,
    string? status, string? method, string? search, int pageNumber)
Task<ServiceResult<Invoice>> GetByIdAsync(int invoiceId)
Task<ServiceResult<Invoice>> GetByAppointmentAsync(int appointmentId)
Task<ServiceResult<Clinic>> GetClinicAsync()
Task<ServiceResult<List<Patient>>> SearchPatientsAsync(string? search)
Task<ServiceResult<Invoice>> CreateAsync(Invoice invoice)
Task<ServiceResult> CollectPaymentAsync(int invoiceId, decimal amount, string? paymentMethod)
Task<ServiceResult> CancelAsync(int invoiceId, string? reason)
ServiceResult Validate(Invoice invoice)
bool IsValidStatus(string? status)
string CanonicalStatus(string? status)
bool IsValidMethod(string? method)
string CanonicalMethod(string? method)
string ComputeStatus(decimal totalAmount, decimal amountPaid)
bool CanCollect(string? status)
bool CanCancel(string? status)
decimal RoundMoney(decimal value)
```

`ClinicManagement.UI`

```csharp
sealed class BillingControl : BaseUserControl      // TitleKey = "billing.title"
sealed class InvoiceForm : Form                     // InvoiceForm(Patient? = null, Appointment? = null)
    Invoice? SavedInvoice { get; }
sealed class PaymentForm : Form                     // PaymentForm(Invoice invoice)
    Invoice? SavedInvoice { get; }
sealed class CancelInvoiceForm : Form               // CancelInvoiceForm(Invoice invoice)
    bool Cancelled { get; }

static class InvoicePrinter
    PrintDocument BuildA4Document(Invoice invoice, Clinic clinic)
    PrintDocument BuildThermalDocument(Invoice invoice, Clinic clinic)
    void PreviewA4(Invoice invoice, Clinic clinic, IWin32Window? owner = null)
    void PreviewThermal(Invoice invoice, Clinic clinic, IWin32Window? owner = null)
    bool PrintA4(Invoice invoice, Clinic clinic)
    bool PrintThermal(Invoice invoice, Clinic clinic)
    void DrawInvoice(Graphics graphics, Rectangle bounds, Invoice invoice, Clinic clinic, bool thermal)

static class InvoiceWorkflow
    Task<InvoiceHookResult> EnsureInvoiceAsync(IWin32Window? owner, Appointment? appointment)
    Task<ServiceResult> ShowPreviewAsync(Invoice? invoice, bool thermal, IWin32Window? owner)

sealed class InvoiceHookResult
    Invoice? Invoice; bool Created; bool Cancelled; bool Failed; string Message
```

### Behaviour implemented

* **Queue number** â€” only `dbo.usp_CreateInvoice` assigns `DailyQueueNumber`
  (called by `InvoiceDAL.CreateAsync` with `@InvoiceID` / `@DailyQueueNumber` output
  parameters). The client never numbers invoices, and the procedure's MERGE + HOLDLOCK
  + retry loop keeps the numbers unique under concurrent creation.
* **Amounts** â€” `TotalAmount` and `Remaining` are the persisted computed columns and are
  never written. The payment status follows the procedure rule: `paid >= total` â†’ Paid,
  `paid <= 0` â†’ Unpaid, otherwise Partial.
* **Validation** â€” patient required, fee `> 0` and `<= 1,000,000`, discount `0..fee`,
  paid `0..total`, method Cash / Card / Wallet / Transfer; the dialog validates inline
  and the BLL validates again before touching the database.
* **One invoice per visit** â€” a second non-cancelled invoice for the same appointment is
  refused (`billing.invoiceExistsForAppointment`); the appointment / queue hooks open the
  existing invoice instead of creating another one.
* **Payments** â€” only Unpaid / Partial invoices, amount `> 0` and `<= Remaining`. The
  UPDATE itself also requires `PaymentStatus IN (Unpaid, Partial)` and
  `AmountPaid + @Amount <= TotalAmount`, so two users cannot overpay concurrently.
  `PaymentMethod` stores the method of the last payment.
* **Cancellation** â€” `BillingCancel` only (Doctor / SuperAdmin), mandatory reason
  (`<= 255` chars); the row is kept with `PaymentStatus = 'Cancelled'` and
  `CancelReason`; a cancelled invoice cannot receive money and cannot be cancelled again.
* **Permissions** â€” `BillingView` for the screen and printing, `BillingCreate` for new
  invoices, `BillingCollectPayment` for payments, `BillingCancel` for cancellation.
  A Receptionist can create invoices and collect payments but cannot cancel (covered by
  the harness). A SuperAdmin has no clinic and sees `billing.noClinic`.
* **Clinic isolation** â€” every read / write filters by `Session.ClinicID`; a patient or
  an invoice of another clinic is refused / not found.
* **Filters** â€” `QueueDate` from / to (both checkable, default today, cleared = no limit,
  inverted range normalized), payment status, payment method, patient name / phone LIKE,
  50 rows per page with first / previous / next / last.
* **Grid** â€” maroon header, read-only, full-row selection, alternating rows, status
  colours (green / yellow / red / grey), status and remaining emphasised, money columns
  right-aligned in LTR and left-aligned in RTL.
* **Printing** â€” clinic header (name, address, phone, logo), invoice / queue numbers,
  patient, amounts table, payment state, cancellation reason and footer; Arabic pages are
  mirrored with `StringFormatFlags.DirectionRightToLeft`. A4 and 80 mm previews are opened
  from the screen; the configured `InvoicePrinter` / `ReceiptPrinter` are used when set.
* **Audit** â€” create / payment / cancellation are written with the three new action
  constants, `TableName = 'Invoices'` and `RecordID = InvoiceID`.
* **Async / errors** â€” all database calls are awaited; exceptions are logged and the user
  sees a localized message. The screen is guarded against completing after it is closed.

### Localization keys added (27 keys â†’ **636** total)

| Key | English | Arabic |
|---|---|---|
| `billing.filterAllStatuses` | All payment statuses | ÙƒÙ„ Ø­Ø§Ù„Ø§Øª Ø§Ù„Ø¯ÙØ¹ |
| `billing.filterAllMethods` | All payment methods | ÙƒÙ„ Ø·Ø±Ù‚ Ø§Ù„Ø¯ÙØ¹ |
| `billing.searchPlaceholder` | Search by patient name or phone... | Ø§Ø¨Ø­Ø« Ø¨Ø§Ø³Ù… Ø§Ù„Ù…Ø±ÙŠØ¶ Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ... |
| `billing.pageSizeHint` | 50 invoices per page | 50 ÙØ§ØªÙˆØ±Ø© ÙÙŠ Ø§Ù„ØµÙØ­Ø© |
| `billing.dateFilterHint` | Clear a date checkbox to remove that limit. | Ø£Ø²Ù„ ØªØ­Ø¯ÙŠØ¯ Ù…Ø±Ø¨Ø¹ Ø§Ù„ØªØ§Ø±ÙŠØ® Ù„Ø¥Ù„ØºØ§Ø¡ Ù‡Ø°Ø§ Ø§Ù„Ø­Ø¯. |
| `billing.noClinic` | This account is not attached to a clinic... | Ù‡Ø°Ø§ Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©... |
| `billing.queueDate` | Queue Date | ØªØ§Ø±ÙŠØ® Ø§Ù„Ø¯ÙˆØ± |
| `billing.amountToPay` | Amount to pay | Ø§Ù„Ù…Ø¨Ù„Øº Ø§Ù„Ù…Ø·Ù„ÙˆØ¨ Ø¯ÙØ¹Ù‡ |
| `billing.payTitle` | Pay Remaining Balance | Ø³Ø¯Ø§Ø¯ Ø§Ù„Ù…ØªØ¨Ù‚ÙŠ |
| `billing.reasonRequired` | A cancellation reason is required. | ÙŠØ¬Ø¨ Ø¥Ø¯Ø®Ø§Ù„ Ø³Ø¨Ø¨ Ø§Ù„Ø¥Ù„ØºØ§Ø¡. |
| `billing.cancelHint` | The invoice stays in the records and is marked as cancelled. | ØªØ¨Ù‚Ù‰ Ø§Ù„ÙØ§ØªÙˆØ±Ø© Ù…Ø­ÙÙˆØ¸Ø© ÙÙŠ Ø§Ù„Ø³Ø¬Ù„Ø§Øª ÙˆØªØ¸Ù‡Ø± Ø¨Ø­Ø§Ù„Ø© Ù…Ù„ØºØ§Ø©. |
| `billing.alreadyCancelled` | This invoice is already cancelled. | Ù‡Ø°Ù‡ Ø§Ù„ÙØ§ØªÙˆØ±Ø© Ù…Ù„ØºØ§Ø© Ø¨Ø§Ù„ÙØ¹Ù„. |
| `billing.alreadyPaid` | This invoice has no remaining balance. | Ù„Ø§ ÙŠÙˆØ¬Ø¯ Ù…Ø¨Ù„Øº Ù…ØªØ¨Ù‚Ù Ø¹Ù„Ù‰ Ù‡Ø°Ù‡ Ø§Ù„ÙØ§ØªÙˆØ±Ø©. |
| `billing.cannotPayCancelled` | A cancelled invoice cannot receive a payment. | Ù„Ø§ ÙŠÙ…ÙƒÙ† ØªØ³Ø¬ÙŠÙ„ Ø¯ÙØ¹Ø© Ù„ÙØ§ØªÙˆØ±Ø© Ù…Ù„ØºØ§Ø©. |
| `billing.paymentFailed` | The payment could not be recorded... | ØªØ¹Ø°Ù‘Ø± ØªØ³Ø¬ÙŠÙ„ Ø§Ù„Ø¯ÙØ¹Ø©... |
| `billing.validation.patientRequired` | Please select a patient. | ÙŠØ±Ø¬Ù‰ Ø§Ø®ØªÙŠØ§Ø± Ø§Ù„Ù…Ø±ÙŠØ¶. |
| `billing.validation.amountRequired` | Please enter an amount greater than zero. | ÙŠØ±Ø¬Ù‰ Ø¥Ø¯Ø®Ø§Ù„ Ù…Ø¨Ù„Øº Ø£ÙƒØ¨Ø± Ù…Ù† ØµÙØ±. |
| `billing.validation.amountExceedsRemaining` | The payment cannot exceed the remaining amount ({0}). | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠØªØ¬Ø§ÙˆØ² Ø§Ù„Ù…Ø¨Ù„Øº Ø§Ù„Ù…Ø¯ÙÙˆØ¹ Ø§Ù„Ù…ØªØ¨Ù‚ÙŠ ({0}). |
| `billing.validation.feeTooLarge` | The examination fee cannot exceed {0}. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ØªØªØ¬Ø§ÙˆØ² Ù‚ÙŠÙ…Ø© Ø§Ù„ÙƒØ´Ù {0}. |
| `billing.validation.invalidMethod` | Unknown payment method. | Ø·Ø±ÙŠÙ‚Ø© Ø§Ù„Ø¯ÙØ¹ ØºÙŠØ± Ù…Ø¹Ø±ÙˆÙØ©. |
| `billing.validation.invalidStatus` | Unknown payment status. | Ø­Ø§Ù„Ø© Ø§Ù„Ø¯ÙØ¹ ØºÙŠØ± Ù…Ø¹Ø±ÙˆÙØ©. |
| `billing.invoiceExistsForAppointment` | An invoice already exists for this appointment: invoice {0}, queue number {1}. | ØªÙˆØ¬Ø¯ ÙØ§ØªÙˆØ±Ø© Ø¨Ø§Ù„ÙØ¹Ù„ Ù„Ù‡Ø°Ø§ Ø§Ù„Ù…ÙˆØ¹Ø¯: ÙØ§ØªÙˆØ±Ø© {0} Ø¨Ø±Ù‚Ù… Ø¯ÙˆØ± {1}. |
| `billing.printNow` | Print the invoice now? | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø·Ø¨Ø§Ø¹Ø© Ø§Ù„ÙØ§ØªÙˆØ±Ø© Ø§Ù„Ø¢Ù†ØŸ |
| `billing.appointmentHint` | Linked appointment: {0} | Ø§Ù„Ù…ÙˆØ¹Ø¯ Ø§Ù„Ù…Ø±ØªØ¨Ø·: {0} |
| `billing.printedOn` | Printed on {0} | ØªÙ…Øª Ø§Ù„Ø·Ø¨Ø§Ø¹Ø© ÙÙŠ {0} |
| `billing.dateFrom` | From date | Ù…Ù† ØªØ§Ø±ÙŠØ® |
| `billing.dateTo` | To date | Ø¥Ù„Ù‰ ØªØ§Ø±ÙŠØ® |

The other `billing.*` keys (title, invoice number, amounts, statuses, methods, print
captions, `billing.saved`, ...) existed since Phase 2 and were reused unchanged.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | âœ… **0 errors, 0 warnings** |
| Functional harness against the real database (**79 checks**) | âœ… **79 checks, 0 failures** |
| Create (Paid / Partial / Unpaid), queue numbers 1-3, computed totals, joined patient name, invoice / queue date | âœ… |
| Validation (no fee, discount > fee, paid > total, invalid method, unknown patient) | âœ… all refused with localized messages |
| Payments (partial, remaining, method update, overpayment, zero amount, cancelled invoice) | âœ… |
| Appointment invoice + duplicate refusal + read by appointment + appointment of another patient | âœ… |
| Cancellation (reason saved, repeat refused, payment refused, blank reason refused, paid invoice cancellable) | âœ… |
| Receptionist can create / collect but **cannot cancel** (`msg.noPermission`) | âœ… |
| Clinic isolation (read, create with a foreign patient, empty page for clinic B) | âœ… |
| Paging (57 invoices â†’ 50 + 7, page beyond the end empty) and filters (status, method, search, date, inverted range) | âœ… |
| **12 parallel `InvoiceBLL.CreateAsync` calls** â†’ 12 distinct queue numbers continuing the sequence; `DailyQueueCounter.LastNumber` matches the highest | âœ… |
| `InvoicePrinter.DrawInvoice` A4 (827Ã—1169) and 80 mm (315Ã—520) rendered into bitmaps | âœ… both contain content |
| Localization (keys present, English + Arabic titles) and UI smoke test (BillingControl on an STA thread, grid bound, read-only, AR â†’ RTL, EN â†’ LTR) | âœ… |
| Database after the checks | âœ… 1 clinic, 1 user, 0 patients, 0 appointments, 0 invoices, 0 queue counters, 0 audit rows (all test data removed) |

The verification harness lived outside the solution
(`%TEMP%\opencode\phase6check`) and is not part of the project.

### Assumptions made in Phase 6

1. **Business day = `QueueDate`** â€” the invoice date defaults to the server date
   (`@QueueDate = NULL`), and all date filters use `QueueDate`, because the queue number
   is per clinic + queue date.
2. **Cancellation of a paid invoice is allowed** for a Doctor (reason mandatory); the
   amounts are kept and the audit log records the cancellation. No refund table exists in
   the schema.
3. **Printing opens a preview** (A4 or 80 mm) so the user chooses the printer; the
   configured `InvoicePrinter` / `ReceiptPrinter` are preselected when set, otherwise the
   Windows default printer is used. Direct printing is available through
   `InvoicePrinter.PrintA4` / `PrintThermal`.
4. **Queue-date filter defaults to today** (both checkboxes checked), matching the daily
   desk workflow; clearing a checkbox removes that bound.
5. **Appointment hook** â€” after check-in (or the "Create Invoice" button) an existing
   non-cancelled invoice of the appointment is shown instead of opening a second one.
   A cancelled invoice does not block a new one.
6. **Double-click** on an invoice pays an open balance (when the user may collect) and
   otherwise opens the A4 preview.
7. **Invoice numbers** are the identity `InvoiceID`; there is no separate document
   number column in the fixed schema. The queue number is the number printed prominently
   on the 80 mm receipt.
8. **A cancelled invoice is never deleted**; it stays visible with the grey row and the
   reason, and it cannot receive payments.
9. **No new NuGet packages and no schema changes** â€” Phase 1 `Invoices`,
   `DailyQueueCounter`, `usp_CreateInvoice` and the CHECK constraints were used as they are.
10. **SuperAdmin** (`ClinicID = NULL`) cannot use the module (no clinic); the screen shows
    `billing.noClinic`.

### Notes for Phase 7 (Prescriptions)

* `InvoiceBLL` shows the pattern for a clinical module: permissions first, clinic from
  `Session.ClinicID`, validation, audit with action constants, and a DAL that owns all
  SQL.
* The appointment / queue hook (`InvoiceWorkflow`) can be reused as a model for the
  prescription hook ("write a prescription now?") after a completed visit.
* `InvoicePrinter` is the reference for any printable document (A4 + thermal, RTL,
  preview / direct print).



## Phase 7 - Part 1 - Prescriptions, allergy alert and history (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `DAL/PrescriptionDAL.cs` | All prescription SQL: paged headers with the joined patient / doctor names and a computed `ItemCount`, read by id with its lines, history of one patient, transactional insert of the header + medicine lines. Every statement is parameterized and filters by `ClinicID`. |
| `DAL/MedicineDAL.cs` | All `dbo.EgyptianMedicines` SQL: paged search, autocomplete / lookup search, read by id, find by English / Arabic trade name (resolves the active ingredient for the allergy check), duplicate name check, count, insert / update / delete. The catalogue is global, so it is not clinic-scoped. |
| `BLL/MedicineBLL.cs` | Medicine dictionary rules: permissions (`MedicinesView` / `MedicinesManage`), validation and max lengths, duplicate trade name, audit logging. |
| `BLL/PrescriptionBLL.cs` | Prescription rules: permissions, clinic from `Session.ClinicID`, doctor = logged-in user, validation, save with allergy audit, the allergy matcher (`FindAllergyConflicts` / `CheckAllergyAsync` / `Normalize`), patient quick search, clinic header lookup. |
| `UI/PrescriptionsControl.cs` | Prescription screen: patient search + allergy / chronic banner, diagnosis, notes, editable medicine grid, save, prescription history of the patient, read-only view. |
| `UI/PrescriptionItemForm.cs` | "Add / edit medicine" dialog: autocomplete from the catalogue (English + Arabic name, active ingredient, form, strength), free text allowed, blocking allergy confirmation written to the audit log. |
| `UI/PrescriptionDetailsForm.cs` | Read-only view of a saved prescription (header, diagnosis, notes, medicine lines). |

### Files modified

| File | Change |
|---|---|
| `Models/Prescription.cs` | Added the non-persisted `ItemCount` (filled by the grid query). |
| `Models/PrescriptionItem.cs` | Added the non-persisted `AllergyConfirmed` and `AllergyMatches` used by the allergy audit. |
| `BLL/AuditBLL.cs` | Added `ActionPrescriptionCreated`, `ActionPrescriptionAllergyWarning`, `ActionPrescriptionAllergyOverride` (plus the medicine / patient-file constants used later in this phase). |
| `Helpers/Localization.cs` | Added 35 `prescriptions.*` keys (Arabic + English); now **671 keys**. |
| `UI/ModuleFactory.cs` | `AppModule.Prescriptions` now returns `new PrescriptionsControl()` instead of the placeholder. |

### Public API created

`ClinicManagement.DAL.PrescriptionDAL`

```csharp
Task<PagedResult<Prescription>> GetPageAsync(int clinicId, int? patientId, DateTime? dateFrom,
    DateTime? dateTo, string? search, int pageNumber, int pageSize)
Task<Prescription?> GetByIdAsync(int clinicId, int prescriptionId)   // header + lines
Task<List<PrescriptionItem>> GetItemsAsync(int clinicId, int prescriptionId)
Task<List<Prescription>> GetHistoryAsync(int clinicId, int patientId, int take = 100)
Task<int> InsertAsync(Prescription prescription)                     // ONE transaction
```

`ClinicManagement.DAL.MedicineDAL`

```csharp
Task<PagedResult<Medicine>> GetPageAsync(string? search, int pageNumber, int pageSize)
Task<List<Medicine>> SearchAsync(string? search, int take = 200)
Task<Medicine?> GetByIdAsync(int medicineId)
Task<Medicine?> FindByNameAsync(string? tradeName)                   // exact first, then LIKE
Task<bool> NameExistsAsync(string tradeNameEn, int? excludeMedicineId = null)
Task<int> CountAsync()
Task<int> InsertAsync(Medicine medicine)  Task<int> UpdateAsync(Medicine medicine)
Task<int> DeleteAsync(int medicineId)
```

`ClinicManagement.BLL.MedicineBLL`

```csharp
const int PageSize = 50;  const int AutocompleteTake = 500;
const int MaxTradeNameLength = 150;  MaxIngredientLength = 150;
const int MaxFormLength = 50;  const int MaxStrengthLength = 50;

Task<ServiceResult<PagedResult<Medicine>>> GetPageAsync(string? search, int pageNumber)
Task<ServiceResult<List<Medicine>>> SearchAsync(string? search, int take = AutocompleteTake)
Task<ServiceResult<Medicine>> GetByIdAsync(int medicineId)
Task<ServiceResult<Medicine>> SaveAsync(Medicine medicine)          // id <= 0 = insert
Task<ServiceResult> DeleteAsync(int medicineId)
ServiceResult Validate(Medicine medicine)
```

`ClinicManagement.BLL.PrescriptionBLL`

```csharp
const int PageSize = 50;  const int PatientSearchTake = 20;  const int HistoryTake = 200;
const int MaxMedicineNameLength = 150;  MaxDoseLength = 50;  MaxFrequencyLength = 50;
const int MaxDurationLength = 50;  MaxInstructionsLength = 255;
const int MaxDiagnosisLength = 4000;  const int MaxNotesLength = 4000;

Task<ServiceResult<PagedResult<Prescription>>> GetPageAsync(int? patientId, DateTime? dateFrom,
    DateTime? dateTo, string? search, int pageNumber)
Task<ServiceResult<Prescription>> GetByIdAsync(int prescriptionId)
Task<ServiceResult<List<Prescription>>> GetHistoryAsync(int patientId)
Task<ServiceResult<List<Patient>>> SearchPatientsAsync(string? search)
Task<ServiceResult<Clinic>> GetClinicAsync()
Task<ServiceResult<Prescription>> CreateAsync(Prescription prescription)
Task LogAllergyOverrideAsync(Patient? patient, string? medicineName, IReadOnlyList<string>? matches)
ServiceResult Validate(Prescription prescription)
List<string> FindAllergyConflicts(string? allergies, string? medicineName, string? activeIngredient)
Task<List<string>> CheckAllergyAsync(Patient? patient, string? medicineName,
    string? activeIngredient = null)
string Normalize(string? text)
```

`ClinicManagement.UI`

```csharp
sealed class PrescriptionsControl : BaseUserControl   // TitleKey = "prescriptions.title"
sealed class PrescriptionItemForm : Form              // PrescriptionItemForm(Patient patient,
                                                      //   PrescriptionItem? existing = null)
    PrescriptionItem? Item { get; }   bool AllergyConfirmed { get; }
sealed class PrescriptionDetailsForm : Form           // PrescriptionDetailsForm(Prescription prescription)
```

### Behaviour implemented

* **Patient first** â€” the doctor searches by name / phone (`LIKE`, parameterized, 20 matches),
  picks the patient in the combo, and the full patient record is reloaded from the database
  (never from the grid) so the allergy text is always fresh.
* **Allergy / chronic banner** â€” `ALLERGY WARNING: <text>` in red (`DangerLight` background)
  when the patient has allergies, `No known allergies recorded.` in grey otherwise, plus the
  chronic diseases line. Both are full-text tooltips.
* **Allergy matcher** â€” the allergy text is split on `, ; / | \r \n ØŒ Ø› + &`; every term of
  at least 3 characters is normalized (lower case, Arabic diacritics / tatweel removed,
  punctuation to space, whitespace collapsed) and compared both ways with the normalized
  medicine name and the resolved active ingredient of the catalogue. A match is a
  **blocking** Yes/No warning in the item dialog; "No" refuses the medicine, "Yes" adds it
  and writes `PrescriptionAllergyOverride` to the audit log immediately.
* **Autocomplete** â€” the medicine box is filled once from the global catalogue (up to 500
  rows) and uses the native `AutoCompleteCustomSource`; the label shows the name, the active
  ingredient, the strength and the form. A name outside the catalogue is accepted as free
  text (`prescriptions.medicineNotFound`).
* **Save** â€” the BLL re-checks every line against the patient's allergies: confirmed matches
  are audited as `PrescriptionAllergyOverride`, unconfirmed matches as
  `PrescriptionAllergyWarning` (defence in depth when the item was not added through the
  dialog), and the save itself as `PrescriptionCreated`.
* **Patient switch** â€” changing or clearing the patient clears the medicines, diagnosis and
  notes, so a prescription can never be written to the wrong patient.
* **History** â€” the last 200 prescriptions of the patient are listed (id, date, doctor,
  diagnosis, medicine count); double-click or "View" loads the full prescription and opens
  the read-only `PrescriptionDetailsForm`.
* **Clinic isolation** â€” every read / write filters by `Session.ClinicID`; a prescription of
  another clinic is not found, and a SuperAdmin (no clinic) sees `prescriptions.noClinic`.
* **Permissions** â€” `PrescriptionsView` for the screen, `PrescriptionsManage` for adding
  medicines and saving; the Receptionist never sees the module in the side navigation and the
  BLL refuses the calls anyway.
* **Async / errors** â€” all database calls are awaited through `RunSafeAsync`; exceptions are
  logged to the log file and the user sees a localized message only.

### Localization keys added (35 keys -> 671 total)

| Key | English | Arabic |
|---|---|---|
| `prescriptions.noClinic` | This account is not attached to a clinic... | Ù‡Ø°Ø§ Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©... |
| `prescriptions.pageSizeHint` | 50 prescriptions per page | 50 Ø±ÙˆØ´ØªØ© ÙÙŠ Ø§Ù„ØµÙØ­Ø© |
| `prescriptions.searchPlaceholder` | Search by patient name or phone... | Ø§Ø¨Ø­Ø« Ø¨Ø§Ø³Ù… Ø§Ù„Ù…Ø±ÙŠØ¶ Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ... |
| `prescriptions.patientHint` | Search by name or phone, then pick the patient from the list. | Ø§Ø¨Ø­Ø« Ø¨Ø§Ù„Ø§Ø³Ù… Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ Ø«Ù… Ø§Ø®ØªØ± Ø§Ù„Ù…Ø±ÙŠØ¶ Ù…Ù† Ø§Ù„Ù‚Ø§Ø¦Ù…Ø©. |
| `prescriptions.selectedPatient` | Patient: {0} | Ø§Ù„Ù…Ø±ÙŠØ¶: {0} |
| `prescriptions.noPatientSelected` | No patient selected... | Ù„Ù… ÙŠØªÙ… Ø§Ø®ØªÙŠØ§Ø± Ù…Ø±ÙŠØ¶... |
| `prescriptions.allergyBanner` | ALLERGY WARNING: {0} | ØªÙ†Ø¨ÙŠÙ‡ Ø­Ø³Ø§Ø³ÙŠØ©: {0} |
| `prescriptions.chronicBanner` | Chronic diseases: {0} | Ø§Ù„Ø£Ù…Ø±Ø§Ø¶ Ø§Ù„Ù…Ø²Ù…Ù†Ø©: {0} |
| `prescriptions.noAllergies` | No known allergies recorded. | Ù„Ø§ ØªÙˆØ¬Ø¯ Ø­Ø³Ø§Ø³ÙŠØ© Ù…Ø³Ø¬Ù„Ø©. |
| `prescriptions.editorTitle` | New Prescription | Ø±ÙˆØ´ØªØ© Ø¬Ø¯ÙŠØ¯Ø© |
| `prescriptions.historyTitle` | Prescription History | Ø³Ø¬Ù„ Ø§Ù„Ø±ÙˆØ´ØªØ§Øª |
| `prescriptions.historyHint` | Select a prescription to view its medicines. | Ø§Ø®ØªØ± Ø±ÙˆØ´ØªØ© Ù„Ø¹Ø±Ø¶ Ø£Ø¯ÙˆÙŠØªÙ‡Ø§. |
| `prescriptions.view` | View | Ø¹Ø±Ø¶ |
| `prescriptions.itemCount` | Medicines | Ø¹Ø¯Ø¯ Ø§Ù„Ø£Ø¯ÙˆÙŠØ© |
| `prescriptions.addItemTitle` | Add Medicine | Ø¥Ø¶Ø§ÙØ© Ø¯ÙˆØ§Ø¡ |
| `prescriptions.editItemTitle` | Edit Medicine | ØªØ¹Ø¯ÙŠÙ„ Ø§Ù„Ø¯ÙˆØ§Ø¡ |
| `prescriptions.removeConfirm` | Remove {0} from this prescription? | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø¥Ø²Ø§Ù„Ø© {0} Ù…Ù† Ù‡Ø°Ù‡ Ø§Ù„Ø±ÙˆØ´ØªØ©ØŸ |
| `prescriptions.itemsEmpty` | No medicines added yet. | Ù„Ù… ØªÙØ¶Ù Ø£Ø¯ÙˆÙŠØ© Ø¨Ø¹Ø¯. |
| `prescriptions.allergyBlocked` | The medicine was NOT added because of the allergy warning. | Ù„Ù… ÙŠÙØ¶Ù Ø§Ù„Ø¯ÙˆØ§Ø¡ Ø¨Ø³Ø¨Ø¨ ØªÙ†Ø¨ÙŠÙ‡ Ø§Ù„Ø­Ø³Ø§Ø³ÙŠØ©. |
| `prescriptions.allergyConfirmed` | Allergy warning confirmed and recorded in the audit log. | ØªÙ… ØªØ£ÙƒÙŠØ¯ ØªÙ†Ø¨ÙŠÙ‡ Ø§Ù„Ø­Ø³Ø§Ø³ÙŠØ© ÙˆØªØ³Ø¬ÙŠÙ„Ù‡ ÙÙŠ Ø³Ø¬Ù„ Ø§Ù„ØªØ¯Ù‚ÙŠÙ‚. |
| `prescriptions.freeTextHint` | If the medicine is not in the dictionary, type its name... | Ø¥Ø°Ø§ Ù„Ù… ÙŠÙƒÙ† Ø§Ù„Ø¯ÙˆØ§Ø¡ ÙÙŠ Ø§Ù„Ø¯Ù„ÙŠÙ„ ÙØ§ÙƒØªØ¨ Ø§Ø³Ù…Ù‡... |
| `prescriptions.medicineNotFound` | Not found in the dictionary - saved as free text. | ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯ ÙÙŠ Ø§Ù„Ø¯Ù„ÙŠÙ„ - Ø³ÙŠÙØ­ÙØ¸ ÙƒÙ†Øµ Ø­Ø±. |
| `prescriptions.detailsTitle` | Prescription #{0} | Ø±ÙˆØ´ØªØ© Ø±Ù‚Ù… {0} |
| `prescriptions.validation.patientRequired` | Please select a patient first. | ÙŠØ±Ø¬Ù‰ Ø§Ø®ØªÙŠØ§Ø± Ø§Ù„Ù…Ø±ÙŠØ¶ Ø£ÙˆÙ„Ø§Ù‹. |
| `prescriptions.selectPatientFirst` | Select a patient before adding medicines. | Ø§Ø®ØªØ± Ø§Ù„Ù…Ø±ÙŠØ¶ Ù‚Ø¨Ù„ Ø¥Ø¶Ø§ÙØ© Ø§Ù„Ø£Ø¯ÙˆÙŠØ©. |
| `prescriptions.diagnosisPlaceholder` | e.g. Acute pharyngitis | Ù…Ø«Ø§Ù„: Ø§Ù„ØªÙ‡Ø§Ø¨ Ø­Ù„Ù‚ Ø­Ø§Ø¯ |
| `prescriptions.notesPlaceholder` | Additional notes for the patient... | Ù…Ù„Ø§Ø­Ø¸Ø§Øª Ø¥Ø¶Ø§ÙÙŠØ© Ù„Ù„Ù…Ø±ÙŠØ¶... |
| `prescriptions.dosePlaceholder` | e.g. 1 tablet | Ù…Ø«Ø§Ù„: Ù‚Ø±Øµ ÙˆØ§Ø­Ø¯ |
| `prescriptions.frequencyPlaceholder` | e.g. twice daily | Ù…Ø«Ø§Ù„: Ù…Ø±ØªØ§Ù† ÙŠÙˆÙ…ÙŠØ§Ù‹ |
| `prescriptions.durationPlaceholder` | e.g. 5 days | Ù…Ø«Ø§Ù„: 5 Ø£ÙŠØ§Ù… |
| `prescriptions.instructionsPlaceholder` | e.g. after meals | Ù…Ø«Ø§Ù„: Ø¨Ø¹Ø¯ Ø§Ù„Ø£ÙƒÙ„ |
| `prescriptions.allergyCheckHint` | Every medicine is compared with the patient's allergies before it is added. | ØªØªÙ… Ù…Ù‚Ø§Ø±Ù†Ø© ÙƒÙ„ Ø¯ÙˆØ§Ø¡ Ø¨Ø­Ø³Ø§Ø³ÙŠØ© Ø§Ù„Ù…Ø±ÙŠØ¶ Ù‚Ø¨Ù„ Ø¥Ø¶Ø§ÙØªÙ‡. |
| `prescriptions.countLabel` | {0} medicine(s) | {0} Ø¯ÙˆØ§Ø¡ |
| `prescriptions.printNow` | Print the prescription now? | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø·Ø¨Ø§Ø¹Ø© Ø§Ù„Ø±ÙˆØ´ØªØ© Ø§Ù„Ø¢Ù†ØŸ |
| `prescriptions.printerNotConnected` | (temporary, replaced by the printer in part 2) | (Ù…Ø¤Ù‚ØªØŒ ÙŠÙØ³ØªØ¨Ø¯Ù„ Ø¨Ø§Ù„Ø·Ø§Ø¨Ø¹Ø© ÙÙŠ Ø§Ù„Ø¬Ø²Ø¡ Ø§Ù„Ø«Ø§Ù†ÙŠ) |

The other `prescriptions.*` keys (medicine, dose, frequency, duration, instructions,
allergyWarning, allergyWarningTitle, saved, medicineSearch, activeIngredient, form,
strength, diagnosis, notes, items, patient, doctorName, date, save, addItem, removeItem,
selectPatient, freeText, noPrescriptions) existed since Phase 2 and were reused unchanged.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | OK **0 errors, 0 warnings** |
| Functional harness against the real database (`%TEMP%\opencode\p7check`, not part of the solution) | OK **21 checks, 0 failures** |
| Allergy matcher: name containment, case / punctuation, active ingredient, Arabic comma + Arabic term, unrelated medicine, empty text, terms shorter than 3 characters | OK 7/7 |
| Catalogue: `SearchAsync(null)` returns rows, `SearchAsync("para")` returns rows (167 medicines) | OK |
| Prescription: insert with 2 lines, read back with lines, dose persisted, empty instruction stored as NULL, joined patient / doctor names | OK |
| Clinic isolation: the same prescription read with another `ClinicID` returns `null` | OK |
| History / paging: new prescription in the history with `ItemCount = 2`, paged query and search return rows | OK |
| Cleanup: the self-test prescription and its lines were deleted, the database is back to its previous state | OK |

### Assumptions made in Phase 7 - Part 1

1. **Allergy matching is textual** â€” there is no allergen dictionary in the fixed schema, so
   the free `Patients.Allergies` text is compared with the medicine name and its active
   ingredient. Conservative containment both ways keeps "Penicillin" matching "Penicillin G";
   cross-reactivity (e.g. penicillin vs cephalosporin) is not inferred.
2. **The warning blocks by default** â€” the Yes/No box defaults to **No**, so a distracted
   Enter key never adds an allergenic medicine.
3. **The doctor may override** the warning (documented clinical decision per patient), and
   both the override and any unconfirmed match are written to the audit log.
4. **The medicine catalogue is global** (no `ClinicID` column by design) and shared by all
   clinics; every user who can write prescriptions can read it, only Doctor / SuperAdmin can
   change it (`MedicinesManage`).
5. **Free-text medicines are allowed** so the doctor is never blocked by a missing catalogue
   entry; the allergy check then relies on the typed name only.
6. **Acting doctor = logged-in user** â€” `Prescriptions.DoctorID` is set by the BLL from
   `Session.CurrentUser`, never by the UI. `AppointmentID` stays NULL (no appointment is
   preselected from this screen yet).
7. **The history list is capped at 200 rows** for one patient instead of being paged, because
   it is a per-patient history shown next to the editor.
8. **No schema change and no new NuGet package** â€” Phase 1 `Prescriptions` /
   `PrescriptionItems` / `EgyptianMedicines` were used as they are.

## Phase 7 - Part 2 - Prescription printing and medicine dictionary (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `UI/PrescriptionPrinter.cs` | Prescription printer: A5 + A4 documents, paginated medicine table, clinic header (name, address, phone, logo), patient (name, age, phone), doctor, date, prescription number, allergy warning, diagnosis, notes, signature line, RTL mirroring, preview and direct print. |
| `UI/MedicinesControl.cs` | Medicine dictionary screen: debounced search, paged grid (50 rows), pager, add / edit / delete. |
| `UI/MedicineForm.cs` | "Add / edit medicine" dialog (English + Arabic trade name, active ingredient, form, strength). |

### Files modified

| File | Change |
|---|---|
| `UI/PrescriptionsControl.cs` | Replaced the Part 1 print placeholder with the real printer: "Print A5" / "Print A4" buttons (save then preview), reprint of a history row, clinic loaded through `PrescriptionBLL.GetClinicAsync`. |
| `UI/PrescriptionDetailsForm.cs` | Optional `Patient` / `Clinic` constructor parameters, "Print A5" / "Print A4" buttons (enabled when both are known). |
| `UI/ModuleFactory.cs` | `AppModule.Medicines` now returns `new MedicinesControl()`. |
| `Helpers/Localization.cs` | Added 13 keys and removed the temporary `prescriptions.printerNotConnected`; now **683 keys**. |

### Public API created

`ClinicManagement.UI.PrescriptionPrinter`

```csharp
PrintDocument BuildA5Document(Prescription prescription, Patient patient, Clinic clinic)
PrintDocument BuildA4Document(Prescription prescription, Patient patient, Clinic clinic)
void PreviewA5(Prescription prescription, Patient patient, Clinic clinic, IWin32Window? owner = null)
void PreviewA4(Prescription prescription, Patient patient, Clinic clinic, IWin32Window? owner = null)
bool PrintA5(Prescription prescription, Patient patient, Clinic clinic)
bool PrintA4(Prescription prescription, Patient patient, Clinic clinic)
void DrawPrescription(Graphics graphics, Rectangle bounds, Prescription prescription, Patient patient,
    Clinic clinic, bool a5, int startItemIndex, out int nextItemIndex)
```

`ClinicManagement.UI`

```csharp
sealed class MedicinesControl : BaseUserControl   // TitleKey = "medicines.title"
sealed class MedicineForm : Form                  // MedicineForm(Medicine? existing = null)
    Medicine? SavedMedicine { get; }
```

`PrescriptionDetailsForm` constructor is now
`PrescriptionDetailsForm(Prescription prescription, Patient? patient = null, Clinic? clinic = null)`.

### Behaviour implemented

* **Layout** â€” A5 (148 x 210 mm) and A4: clinic header with the optional logo (placed on the
  right in Arabic), maroon rule, centred title, patient line (name, age, phone), doctor and
  date, prescription number, a red allergy band when the patient has allergies, diagnosis and
  notes, the maroon Rx table (`#`, medicine, dose, frequency, duration, instructions) with
  alternating rows, then a signature line and the print timestamp.
* **Pagination** â€” the table stops above the footer and `HasMorePages` continues with the
  remaining lines; a page that cannot hold a single row stops the loop instead of printing
  empty pages.
* **RTL** â€” every string goes through one `DrawText` helper that adds
  `StringFormatFlags.DirectionRightToLeft`, so Arabic pages are mirrored (columns, header and
  footer included) while numbers keep their reading order.
* **Printing** â€” "Print A5" / "Print A4" in the editor save the draft first (a prescription
  must exist before it can be printed), then open the preview; "Save" asks
  `prescriptions.printNow`; the history "Reprint" button reloads the full prescription and
  previews it in A5; the read-only details dialog offers both formats.
* **Printer choice** â€” `Application.InvoicePrinter` is reused for prescriptions (no new
  setting, no schema change); when it is empty the Windows default printer is used, and an
  unavailable printer is logged and falls back.
* **Medicine dictionary** â€” search on both trade names, the active ingredient and the form,
  `OFFSET / FETCH` paging (50 rows), first / previous / next / last, page info and total count.
  Add / edit through the dialog, delete with a confirmation. A duplicate English trade name is
  refused by the BLL with `medicines.validation.duplicateName`. Deleting keeps old
  prescriptions intact because `PrescriptionItems` stores the medicine TEXT.
* **Global catalogue** â€” `dbo.EgyptianMedicines` has no `ClinicID` by design, so the screen is
  not clinic-scoped and `medicines.sharedHint` says so; a SuperAdmin can maintain it.
* **Permissions** â€” `MedicinesView` for the screen, `MedicinesManage` for add / edit / delete
  (Doctor and SuperAdmin only; the Receptionist neither sees the module nor passes the BLL).
* **Async / errors** â€” all calls awaited, exceptions logged, localized messages only.

### Localization keys added (13 added, 1 removed -> 683 total)

| Key | English | Arabic |
|---|---|---|
| `prescriptions.patient` | Patient | Ø§Ù„Ù…Ø±ÙŠØ¶ |
| `prescriptions.rxTitle` | Prescription | Ø±ÙˆØ´ØªØ© Ø·Ø¨ÙŠØ© |
| `prescriptions.rxNumber` | Prescription No. | Ø±Ù‚Ù… Ø§Ù„Ø±ÙˆØ´ØªØ© |
| `prescriptions.doctorSignature` | Doctor's signature | ØªÙˆÙ‚ÙŠØ¹ Ø§Ù„Ø·Ø¨ÙŠØ¨ |
| `prescriptions.printA5` | Print A5 | Ø·Ø¨Ø§Ø¹Ø© A5 |
| `prescriptions.printA4` | Print A4 | Ø·Ø¨Ø§Ø¹Ø© A4 |
| `prescriptions.reprint` | Reprint | Ø¥Ø¹Ø§Ø¯Ø© Ø§Ù„Ø·Ø¨Ø§Ø¹Ø© |
| `prescriptions.printFailed` | The prescription could not be printed. Check the printer. | ØªØ¹Ø°Ù‘Ø±Øª Ø·Ø¨Ø§Ø¹Ø© Ø§Ù„Ø±ÙˆØ´ØªØ©. ØªØ­Ù‚Ù‚ Ù…Ù† Ø§Ù„Ø·Ø§Ø¨Ø¹Ø©. |
| `medicines.sharedHint` | The medicine dictionary is shared by all clinics of the system. | Ø¯Ù„ÙŠÙ„ Ø§Ù„Ø£Ø¯ÙˆÙŠØ© Ù…Ø´ØªØ±Ùƒ Ø¨ÙŠÙ† Ø¬Ù…ÙŠØ¹ Ø¹ÙŠØ§Ø¯Ø§Øª Ø§Ù„Ù†Ø¸Ø§Ù…. |
| `medicines.nameHint` | The English trade name is required. The Arabic name and the other fields are optional. | Ø§Ù„Ø§Ø³Ù… Ø§Ù„ØªØ¬Ø§Ø±ÙŠ Ø§Ù„Ø¥Ù†Ø¬Ù„ÙŠØ²ÙŠ Ù…Ø·Ù„ÙˆØ¨. Ø§Ù„Ø§Ø³Ù… Ø§Ù„Ø¹Ø±Ø¨ÙŠ ÙˆØ¨Ø§Ù‚ÙŠ Ø§Ù„Ø­Ù‚ÙˆÙ„ Ø§Ø®ØªÙŠØ§Ø±ÙŠØ©. |
| `medicines.pageSizeHint` | 50 medicines per page | 50 Ø¯ÙˆØ§Ø¡Ù‹ ÙÙŠ Ø§Ù„ØµÙØ­Ø© |
| `medicines.totalCount` | {0} medicines in the dictionary | {0} Ø¯ÙˆØ§Ø¡Ù‹ ÙÙŠ Ø§Ù„Ø¯Ù„ÙŠÙ„ |
| `medicines.deleteConfirmName` | Delete '{0}' from the dictionary? Old prescriptions keep the name. | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø­Ø°Ù '{0}' Ù…Ù† Ø§Ù„Ø¯Ù„ÙŠÙ„ØŸ Ø§Ù„Ø±ÙˆØ´ØªØ§Øª Ø§Ù„Ù‚Ø¯ÙŠÙ…Ø© ØªØ­ØªÙØ¸ Ø¨Ø§Ù„Ø§Ø³Ù…. |

Removed: `prescriptions.printerNotConnected` (temporary Part 1 placeholder).

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | OK **0 errors, 0 warnings** |
| Functional harness (`%TEMP%\opencode\p7check`) after Part 2 | OK **35 checks, 0 failures** |
| Medicine CRUD: insert, duplicate name detected, read back, update, find by trade name, search, delete | OK 7/7 |
| Print render A5 (583 x 827) and A4 (827 x 1169) into bitmaps: content present, all 3 items consumed | OK 4/4 |
| Long prescription (80 lines) on A5: page 1 truncated, page 2 continues and ends | OK 2/2 |
| Arabic (RTL) page renders content without exception | OK |
| Localization scan: every literal `L.T("...")` key used in UI / BLL / Helpers exists in the dictionary | OK (0 missing) |
| `appsettings.json` unchanged by the harness (language not persisted) | OK |

### Assumptions made in Phase 7 - Part 2

1. **A prescription must be saved before printing** â€” "Print A5" / "Print A4" save the draft
   first, so the printed document always has a prescription number and is in the history.
2. **A5 is the default format** for a prescription; A4 is offered for clinics that file the
   whole visit on one sheet.
3. **`Application.InvoicePrinter` is reused** as the prescription printer (no new setting was
   added to the configuration file, and the fixed schema has no prescription printer column).
4. **Deleting a catalogue entry is allowed** for a Doctor / SuperAdmin; prescriptions already
   saved keep the medicine name as text, so the history is never broken.
5. **No schema change and no new NuGet package**; `System.Drawing.Printing` is part of WinForms.

## Phase 7 - Part 3 - Patient files (VARBINARY in the database) (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `DAL/PatientFileDAL.cs` | All `dbo.PatientFiles` SQL: metadata list with `DATALENGTH` (content not loaded), read by id with the `VARBINARY(MAX)` content, count + total size, insert, delete. Every statement is parameterized and filtered by `ClinicID`. |
| `BLL/PatientFileBLL.cs` | Rules: permissions, clinic from the session, patient belongs to the clinic, JPG / PNG / PDF only, 10 MB limit, magic-byte check, upload from disk, export to disk, delete, audit of upload / export / delete. |
| `UI/PatientFilesPanel.cs` | Reusable files panel: toolbar (upload / open / save as / delete / refresh), maroon grid (date, name, type, description, size, uploaded by), localized status line, image viewer / PDF hand-off. |
| `UI/PatientFilesControl.cs` | Patient Files module: patient search (name / phone) + the panel for the selected patient. |
| `UI/PatientFileUploadForm.cs` | "Upload patient file" dialog: file picker, description, inline size / type validation. |
| `UI/FileViewerForm.cs` | Image viewer (fit / actual size / zoom / open with default app / save a copy). |

### Files modified

| File | Change |
|---|---|
| `Models/PatientFile.cs` | Added `StoredSize` (size computed by SQL) and used it as the fallback of `FileSizeBytes`. |
| `UI/PatientProfileForm.cs` | The Files tab now hosts the real `PatientFilesPanel` (upload / open / export / delete) instead of a read-only summary; the old summary grid is kept but hidden (no data loaded). |
| `UI/ModuleFactory.cs` | `AppModule.PatientFiles` now returns `new PatientFilesControl()`. |
| `Helpers/Localization.cs` | Added 30 `files.*` keys; now **713 unique keys** (a duplicated `files.deleted` line found during verification was removed). |

### Public API created

```csharp
ClinicManagement.DAL.PatientFileDAL
Task<List<PatientFile>> GetListAsync(int clinicId, int patientId)      // metadata + size, no content
Task<PatientFile?> GetByIdAsync(int clinicId, int fileId)              // WITH the VARBINARY content
Task<(int Count, long TotalBytes)> GetStatsAsync(int clinicId, int patientId)
Task<int> InsertAsync(PatientFile file)                                // returns the new FileID
Task<int> DeleteAsync(int clinicId, int fileId)

ClinicManagement.BLL.PatientFileBLL
const long MaxFileSizeBytes = 10 * 1024 * 1024;
static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".pdf" };
Task<ServiceResult<List<PatientFile>>> GetFilesAsync(int patientId)
Task<ServiceResult<PatientFile>> GetFileAsync(int fileId)
Task<ServiceResult<(int Count, long TotalBytes)>> GetStatsAsync(int patientId)
Task<ServiceResult<PatientFile>> UploadAsync(int patientId, string? sourcePath, string? description)
Task<ServiceResult> ExportAsync(int fileId, string? targetPath)
Task<ServiceResult> DeleteAsync(int fileId)
ServiceResult ValidateSizeAndExtension(string? extension, long sizeBytes)
string NormalizeExtension(string? fileName)
bool LooksLikeExpectedContent(string extension, byte[]? data)
bool IsImage(string? fileType)

ClinicManagement.UI
sealed class PatientFilesControl : BaseUserControl     // TitleKey = "files.title"
sealed class PatientFilesPanel : UserControl
    void SetPatient(Patient? patient)
    Task ReloadAsync()
    void ApplyTexts()
    static string FormatSize(long bytes)
sealed class PatientFileUploadForm : Form               // PatientFileUploadForm(Patient patient)
    string? SelectedPath { get; }   string? Description { get; }
sealed class FileViewerForm : Form                      // FileViewerForm(PatientFile file)
```

### Behaviour implemented

* **Files live in the database** â€” `PatientFiles.FileData` is written as one
  `VARBINARY(MAX)` parameter (`Size = -1`); no path is stored, so moving the database moves
  the files, and a backup contains them.
* **Validation before writing** â€” the extension must be `.jpg` / `.jpeg` / `.png` / `.pdf`,
  the file must not be empty and must be `<= 10 MB`, and the magic bytes are verified
  (`%PDF`, `\x89PNG`, `\xFF\xD8\xFF`) so a renamed `.txt` is refused with `files.invalidType`.
* **Two-phase size check** â€” the `FileInfo.Length` is checked before reading and the real
  byte length again after reading, so a file growing while it is read cannot bypass the limit.
* **Clinic isolation** â€” the clinic comes from `Session.ClinicID` for every statement; a file
  of another clinic is not listed, not opened, not exported and not deleted (verified).
* **Patient check** â€” the patient must exist in the session clinic (`PatientDAL.GetByIdAsync`),
  so a file can never be attached to another clinic's patient.
* **Permissions** â€” `PatientFilesView` for the screen / panel, opening and exporting;
  `PatientFilesManage` for upload and delete. A Receptionist is refused by the BLL even if the
  screen were reachable.
* **Preview** â€” JPG / PNG open in the built-in viewer (fit to window, actual size, zoom +/-,
  open with the default Windows app, save a copy). PDFs are written to
  `%TEMP%\ClinicMS\PatientFiles\` and handed to the default PDF application.
* **Export / Save As** â€” the bytes are written to the chosen path and the action is audited
  (`PatientFileExported`); upload and delete are audited as well
  (`PatientFileUploaded` / `PatientFileDeleted`).
* **Patient profile integration** â€” the Files tab of `PatientProfileForm` shows the same panel,
  so a doctor can attach an X-ray or a lab PDF directly from the patient profile; the tab still
  shows `patients.filesHidden` when the role has no file permission.
* **Status line** â€” number of files and total size (`files.countLabel`), or `files.noFiles`.
* **Async / errors** â€” every database call is awaited; exceptions are logged and the user sees
  a localized message. A missing / unreadable source file and a refused write target have their
  own messages.

### Localization keys added (30 keys -> 713 total)

| Key | English | Arabic |
|---|---|---|
| `files.noClinic` | This account is not attached to a clinic... | Ù‡Ø°Ø§ Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©... |
| `files.patientHint` | Search the patient by name or phone... | Ø§Ø¨Ø­Ø« Ø¹Ù† Ø§Ù„Ù…Ø±ÙŠØ¶ Ø¨Ø§Ù„Ø§Ø³Ù… Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ... |
| `files.searchPlaceholder` | Search by patient name or phone... | Ø§Ø¨Ø­Ø« Ø¨Ø§Ø³Ù… Ø§Ù„Ù…Ø±ÙŠØ¶ Ø£Ùˆ Ø±Ù‚Ù… Ø§Ù„Ù‡Ø§ØªÙ... |
| `files.selectPatient` | Select a patient to see the files. | Ø§Ø®ØªØ± Ù…Ø±ÙŠØ¶Ø§Ù‹ Ù„Ø¹Ø±Ø¶ Ø§Ù„Ù…Ù„ÙØ§Øª. |
| `files.uploadHint` | Files of {0}. Upload, open, export or delete them here. | Ù…Ù„ÙØ§Øª {0}. ÙŠÙ…ÙƒÙ†Ùƒ Ø±ÙØ¹Ù‡Ø§ Ø£Ùˆ ÙØªØ­Ù‡Ø§ Ø£Ùˆ ØªØµØ¯ÙŠØ±Ù‡Ø§ Ø£Ùˆ Ø­Ø°ÙÙ‡Ø§ Ù…Ù† Ù‡Ù†Ø§. |
| `files.countLabel` | {0} file(s) - {1} in total | {0} Ù…Ù„Ù - Ø§Ù„Ø­Ø¬Ù… Ø§Ù„Ø¥Ø¬Ù…Ø§Ù„ÙŠ {1} |
| `files.size` | Size | Ø§Ù„Ø­Ø¬Ù… |
| `files.saveAs` | Save As | Ø­ÙØ¸ Ø¨Ø§Ø³Ù… |
| `files.uploadTitle` | Upload Patient File | Ø±ÙØ¹ Ù…Ù„Ù Ù…Ø±ÙŠØ¶ |
| `files.uploadTo` | Upload a file to: {0} | Ø±ÙØ¹ Ù…Ù„Ù Ù„Ù„Ù…Ø±ÙŠØ¶: {0} |
| `files.filePath` | File | Ø§Ù„Ù…Ù„Ù |
| `files.browse` | Browse... | Ø§Ø³ØªØ¹Ø±Ø§Ø¶... |
| `files.limits` | Allowed types: JPG, PNG or PDF - maximum size 10 MB. | Ø§Ù„Ø£Ù†ÙˆØ§Ø¹ Ø§Ù„Ù…Ø³Ù…ÙˆØ­Ø©: JPG Ø£Ùˆ PNG Ø£Ùˆ PDF - Ø§Ù„Ø­Ø¯ Ø§Ù„Ø£Ù‚ØµÙ‰ 10 Ù…ÙŠØ¬Ø§Ø¨Ø§ÙŠØª. |
| `files.selectedInfo` | Selected: {0} ({1}) | Ø§Ù„Ù…Ø­Ø¯Ø¯: {0} ({1}) |
| `files.selectFile` | Choose a file first. | Ø§Ø®ØªØ± Ù…Ù„ÙØ§Ù‹ Ø£ÙˆÙ„Ø§Ù‹. |
| `files.openFilter` | Images and PDF (*.jpg;...)|... | Ø§Ù„ØµÙˆØ± Ùˆ PDF (*.jpg;...)|... |
| `files.saveFilter` | All files (*.*)|*.* | ÙƒÙ„ Ø§Ù„Ù…Ù„ÙØ§Øª (*.*)|*.* |
| `files.previewTitle` | File Preview | Ù…Ø¹Ø§ÙŠÙ†Ø© Ø§Ù„Ù…Ù„Ù |
| `files.fitToWindow` | Fit to window | Ù…Ù„Ø§Ø¡Ù…Ø© Ø§Ù„Ù†Ø§ÙØ°Ø© |
| `files.actualSize` | Actual size | Ø§Ù„Ø­Ø¬Ù… Ø§Ù„Ø£ØµÙ„ÙŠ |
| `files.openExternally` | Open with default app | ÙØªØ­ Ø¨Ø§Ù„ØªØ·Ø¨ÙŠÙ‚ Ø§Ù„Ø§ÙØªØ±Ø§Ø¶ÙŠ |
| `files.cannotPreview` | This file cannot be previewed inside the application. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ù…Ø¹Ø§ÙŠÙ†Ø© Ù‡Ø°Ø§ Ø§Ù„Ù…Ù„Ù Ø¯Ø§Ø®Ù„ Ø§Ù„Ø¨Ø±Ù†Ø§Ù…Ø¬. |
| `files.openFailed` | The file could not be opened. | ØªØ¹Ø°Ù‘Ø± ÙØªØ­ Ø§Ù„Ù…Ù„Ù. |
| `files.sourceMissing` | The selected file does not exist or cannot be read. | Ø§Ù„Ù…Ù„Ù Ø§Ù„Ù…Ø­Ø¯Ø¯ ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯ Ø£Ùˆ Ù„Ø§ ÙŠÙ…ÙƒÙ† Ù‚Ø±Ø§Ø¡ØªÙ‡. |
| `files.readFailed` | The selected file could not be read... | ØªØ¹Ø°Ù‘Ø±Øª Ù‚Ø±Ø§Ø¡Ø© Ø§Ù„Ù…Ù„Ù Ø§Ù„Ù…Ø­Ø¯Ø¯... |
| `files.emptyFile` | The selected file is empty. | Ø§Ù„Ù…Ù„Ù Ø§Ù„Ù…Ø­Ø¯Ø¯ ÙØ§Ø±Øº. |
| `files.targetRequired` | Choose where to save the file. | Ø§Ø®ØªØ± Ù…ÙƒØ§Ù† Ø­ÙØ¸ Ø§Ù„Ù…Ù„Ù. |
| `files.exported` | The file was saved to the selected folder. | ØªÙ… Ø­ÙØ¸ Ø§Ù„Ù…Ù„Ù ÙÙŠ Ø§Ù„Ù…Ø¬Ù„Ø¯ Ø§Ù„Ù…Ø­Ø¯Ø¯. |
| `files.exportFailed` | The file could not be saved to the selected folder. | ØªØ¹Ø°Ù‘Ø± Ø­ÙØ¸ Ø§Ù„Ù…Ù„Ù ÙÙŠ Ø§Ù„Ù…Ø¬Ù„Ø¯ Ø§Ù„Ù…Ø­Ø¯Ø¯. |
| `files.deleteConfirmName` | Delete '{0}' permanently? | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø­Ø°Ù '{0}' Ù†Ù‡Ø§Ø¦ÙŠØ§Ù‹ØŸ |

The other `files.*` keys (title, upload, open, delete, fileName, fileType, description,
uploadDate, uploadedBy, view, maxSize, invalidType, deleteConfirm, saved, deleted, noFiles)
existed since Phase 2 and were reused unchanged.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | OK **0 errors, 0 warnings** |
| Functional harness after Part 3 (`%TEMP%\opencode\p7check`) | OK **50 checks, 0 failures** (21 Part 1 + 14 Part 2 + 15 Part 3) |
| Upload PNG + PDF through `PatientFileBLL` as a Doctor | OK 2/2 |
| Metadata list contains both files with the SQL size (`DATALENGTH`) and no content | OK 2/2 |
| Content loaded by id for viewing | OK |
| Export to disk: file written, byte length equals the stored length | OK |
| Renamed text file (`fake.jpg`) refused by the magic-byte check | OK |
| `.txt` refused, size limit rule, empty-file rule, image detection | OK 4/4 |
| Another clinic cannot open the file; Receptionist refused by the BLL | OK 2/2 |
| Delete + cleanup: both files removed, no row left | OK |
| Localization scan: every literal `L.T("...")` key exists; **713 keys, 0 duplicates** | OK |
| UI smoke test on an STA thread: `PatientFilesPanel` (AR + EN), `FileViewerForm`, `PatientFileUploadForm` build and dispose without exception | OK |
| Database after the checks | OK 0 files, 0 prescriptions, 167 medicines, 19 pre-existing audit rows (only the 5 audit rows created by the harness were removed) |

### Assumptions made in Phase 7 - Part 3

1. **The Files tab of the patient profile is the same panel as the module** â€” one implementation,
   two entry points, so upload / delete cannot behave differently between screens.
2. **PDFs are not rendered inside the application** (no PDF library is allowed); they are
   written to `%TEMP%\ClinicMS\PatientFiles` and opened with the default Windows viewer. The
   temporary copy is left for the external application and can be cleaned by Windows.
3. **Delete is permanent** (`DELETE`), as in the schema there is no soft-delete column for
   `PatientFiles`; a confirmation dialog is shown and the action is audited.
4. **The magic-byte check is used instead of a MIME sniffing library** (only the allowed
   packages may be referenced).
5. **The 10 MB limit is a hard business rule** (`PatientFileBLL.MaxFileSizeBytes`); the grid
   shows the stored size and the panel shows the total per patient.
6. **No schema change and no new NuGet package** â€” `PatientFiles` (with `VARBINARY(MAX)`) was
   used exactly as created in Phase 1.

---

## Phase 7 - Summary (COMPLETED)

### Screens now real (no more placeholders)

| Module | Screen | Permissions |
|---|---|---|
| Prescriptions | `PrescriptionsControl` + item dialog + details + A5/A4 printer | `PrescriptionsView` / `PrescriptionsManage` |
| Medicines | `MedicinesControl` + `MedicineForm` | `MedicinesView` / `MedicinesManage` |
| Patient Files | `PatientFilesControl` + `PatientFilesPanel` + upload dialog + viewer | `PatientFilesView` / `PatientFilesManage` |

`ModuleFactory` now creates: Patients, Appointments, DailyQueue, Billing, **Prescriptions,
Medicines, PatientFiles**, Clinics, Users. Only the not-yet-phased modules (Reports, Expenses,
Settings, Backup, Audit Log, ...) still fall back to the localized placeholder.

### Files added in Phase 7 (16)

`DAL/PrescriptionDAL.cs`, `DAL/MedicineDAL.cs`, `DAL/PatientFileDAL.cs`,
`BLL/PrescriptionBLL.cs`, `BLL/MedicineBLL.cs`, `BLL/PatientFileBLL.cs`,
`UI/PrescriptionsControl.cs`, `UI/PrescriptionItemForm.cs`, `UI/PrescriptionDetailsForm.cs`,
`UI/PrescriptionPrinter.cs`, `UI/MedicinesControl.cs`, `UI/MedicineForm.cs`,
`UI/PatientFilesControl.cs`, `UI/PatientFilesPanel.cs`, `UI/PatientFileUploadForm.cs`,
`UI/FileViewerForm.cs`.

### Files modified in Phase 7 (7)

`Models/Prescription.cs`, `Models/PrescriptionItem.cs`, `Models/PatientFile.cs`,
`BLL/AuditBLL.cs`, `Helpers/Localization.cs`, `UI/ModuleFactory.cs`,
`UI/PatientProfileForm.cs`.

### Totals

* `dotnet build`: **0 errors, 0 warnings**.
* Localization: **713 keys** (Arabic + English), no duplicate, no missing literal key.
* Functional harness: **50 checks, 0 failures**, all test data removed afterwards.
* Audit actions added: `PrescriptionCreated`, `PrescriptionAllergyWarning`,
  `PrescriptionAllergyOverride`, `MedicineCreated`, `MedicineUpdated`, `MedicineDeleted`,
  `PatientFileUploaded`, `PatientFileDeleted`, `PatientFileExported`.

### Notes for Phase 8

* The three clinical modules follow the same shape: DAL owns the SQL and the clinic filter,
  BLL owns permissions / validation / audit, the UI only displays localized messages â€” reuse
  `PrescriptionsControl` (patient picker + editor + history) and `BillingControl` (paged grid +
  filters) as templates for Expenses and Reports.
* `PrescriptionPrinter.DrawPrescription` shows how to render a paginated, RTL-aware document
  into any `Graphics`; the same pattern fits an expenses report or a patient summary.
* The allergy matcher (`PrescriptionBLL.FindAllergyConflicts`) is the place to extend if a real
  allergen dictionary is ever added; it is pure and unit-testable.
* `PatientFilesPanel` is already reusable: any screen that needs "files of a patient" can host
  it and call `SetPatient`.
* Remaining placeholders: Reports, Expenses, Settings, Backup, Audit Log.

---

## Phase 8 - Part 1 - Expenses (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `DAL/ExpenseDAL.cs` | All `dbo.Expenses` SQL: paged filtered read, filtered SUM (period total), read by id, insert, update, delete. Every statement is parameterized and filtered by `ClinicID`. |
| `BLL/ExpenseBLL.cs` | Expenses rules: permissions (`ExpensesView` / `ExpensesManage`), clinic + creator from the session, validation, normalization, audit logging. |
| `UI/ExpensesControl.cs` | Expenses screen: paged grid (50 rows), date range (default = current month), debounced item search, period total, add / edit / delete, row counter and pager. |
| `UI/ExpenseForm.cs` | "Add / edit expense" dialog: item name, date, amount (`NumericUpDown`, 2 decimals), description, inline localized validation. |

### Files modified

| File | Change |
|---|---|
| `BLL/AuditBLL.cs` | Added `ActionExpenseCreated`, `ActionExpenseUpdated`, `ActionExpenseDeleted`. |
| `Helpers/Localization.cs` | Added 15 `expenses.*` keys (Arabic + English). |
| `UI/ModuleFactory.cs` | `AppModule.Expenses` now returns `new ExpensesControl()` instead of the placeholder. |

### Public API created

```csharp
ClinicManagement.DAL.ExpenseDAL
Task<PagedResult<Expense>> GetPageAsync(int clinicId, DateTime? dateFrom, DateTime? dateTo, string? search, int pageNumber, int pageSize)
Task<decimal> GetTotalAsync(int clinicId, DateTime? dateFrom, DateTime? dateTo, string? search)
Task<Expense?> GetByIdAsync(int clinicId, int expenseId)
Task<int> InsertAsync(Expense expense)
Task<int> UpdateAsync(Expense expense)          // WHERE ExpenseID AND ClinicID
Task<int> DeleteAsync(int clinicId, int expenseId)

ClinicManagement.BLL.ExpenseBLL
const int PageSize = 50;  const int MaxItemNameLength = 150;
const int MaxDescriptionLength = 255;  const decimal MaxAmount = 1_000_000m;

Task<ServiceResult<PagedResult<Expense>>> GetPageAsync(DateTime? dateFrom, DateTime? dateTo, string? search, int pageNumber)
Task<ServiceResult<decimal>> GetTotalAsync(DateTime? dateFrom, DateTime? dateTo, string? search)
Task<ServiceResult<Expense>> GetByIdAsync(int expenseId)
Task<ServiceResult<Expense>> CreateAsync(Expense expense)
Task<ServiceResult> UpdateAsync(Expense expense)
Task<ServiceResult> DeleteAsync(int expenseId)
ServiceResult Validate(Expense expense)
void Normalize(Expense expense)

ClinicManagement.UI
sealed class ExpensesControl : BaseUserControl   // TitleKey = "expenses.title"
sealed class ExpenseForm : Form                  // ExpenseForm(Expense? existing = null)
    Expense? SavedExpense { get; }
```

### Behaviour implemented

* **Server-side paging** â€” `OFFSET / FETCH NEXT`, 50 rows per page, First / Previous /
  Page X of Y / Next / Last and a total row counter.
* **Period total** â€” `SUM(Amount)` of the whole filtered range (not only the current page),
  computed by SQL Server with the same parameters as the page query and shown under the grid
  (`expenses.totalForRange`, money formatted with the current culture).
* **Filters** â€” optional from / to date (two checkable `DateTimePicker`s, default = first day
  of the current month â€¦ today), "This month" and "All dates" buttons, debounced item-name
  search (350 ms, `LIKE '%term%'`, parameterized) with immediate search on Enter.
* **Add / edit** â€” full dialog; amount `NumericUpDown` (`DECIMAL(18,2)`), description optional,
  date picker limited to today or earlier; the BLL validates again before saving.
* **Delete** â€” confirmation with the item name; the row is removed (`Expenses` has no soft
  delete column) and the action is audited.
* **Clinic isolation** â€” the clinic always comes from `Session.ClinicID`; every SELECT /
  UPDATE / DELETE contains `ClinicID = @ClinicID`. The creator is the logged-in user
  (`CreatedBy`), never a value from the UI.
* **Permissions** â€” `ExpensesView` for the screen / totals; `ExpensesManage` for add / edit /
  delete (Doctor + SuperAdmin only). A Receptionist neither sees the module nor passes the BLL.
  A SuperAdmin (no clinic) sees `expenses.noClinic` and disabled controls.
* **Audit** â€” `ExpenseCreated` / `ExpenseUpdated` / `ExpenseDeleted` with
  `TableName = 'Expenses'` and `RecordID = ExpenseID` (best effort, never blocks the save).
* **Reload safety** â€” `_loadVersion` + `_pendingReload`, so stale responses never overwrite
  newer ones and no refresh is lost after a save / delete.

### Localization keys added (15 keys)

| Key | English | Arabic |
|---|---|---|
| `expenses.noClinic` | This account is not attached to a clinic, so it has no expensesâ€¦ | Ù‡Ø°Ø§ Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©â€¦ |
| `expenses.pageSizeHint` | 50 expenses per page | 50 Ù…ØµØ±ÙˆÙØ§Ù‹ ÙÙŠ Ø§Ù„ØµÙØ­Ø© |
| `expenses.searchPlaceholder` | Search by item name... | Ø§Ø¨Ø­Ø« Ø¨Ø§Ø³Ù… Ø§Ù„Ø¨Ù†Ø¯... |
| `expenses.dateFrom` | From date | Ù…Ù† ØªØ§Ø±ÙŠØ® |
| `expenses.dateTo` | To date | Ø¥Ù„Ù‰ ØªØ§Ø±ÙŠØ® |
| `expenses.thisMonth` | This month | Ù‡Ø°Ø§ Ø§Ù„Ø´Ù‡Ø± |
| `expenses.allDates` | All dates | ÙƒÙ„ Ø§Ù„ØªÙˆØ§Ø±ÙŠØ® |
| `expenses.totalForRange` | Total of the selected period: {0} | Ø¥Ø¬Ù…Ø§Ù„ÙŠ Ø§Ù„ÙØªØ±Ø© Ø§Ù„Ù…Ø­Ø¯Ø¯Ø©: {0} |
| `expenses.itemPlaceholder` | e.g. Electricity bill | Ù…Ø«Ø§Ù„: ÙØ§ØªÙˆØ±Ø© Ø§Ù„ÙƒÙ‡Ø±Ø¨Ø§Ø¡ |
| `expenses.descriptionPlaceholder` | Optional details... | ØªÙØ§ØµÙŠÙ„ Ø§Ø®ØªÙŠØ§Ø±ÙŠØ©... |
| `expenses.formHint` | The expense date cannot be in the future. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠÙƒÙˆÙ† ØªØ§Ø±ÙŠØ® Ø§Ù„Ù…ØµØ±ÙˆÙ ÙÙŠ Ø§Ù„Ù…Ø³ØªÙ‚Ø¨Ù„. |
| `expenses.deleteConfirmName` | Delete the expense '{0}'? This cannot be undone. | Ù‡Ù„ ØªØ±ÙŠØ¯ Ø­Ø°Ù Ø§Ù„Ù…ØµØ±ÙˆÙ '{0}'ØŸ Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø§Ù„ØªØ±Ø§Ø¬Ø¹ Ø¹Ù† Ø§Ù„Ø­Ø°Ù. |
| `expenses.validation.itemTooLong` | The item name cannot exceed {0} characters. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠØªØ¬Ø§ÙˆØ² Ø§Ø³Ù… Ø§Ù„Ø¨Ù†Ø¯ {0} Ø­Ø±ÙØ§Ù‹. |
| `expenses.validation.amountTooLarge` | The amount cannot exceed {0}. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠØªØ¬Ø§ÙˆØ² Ø§Ù„Ù…Ø¨Ù„Øº {0}. |
| `expenses.validation.dateFuture` | The expense date cannot be in the future. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ÙŠÙƒÙˆÙ† ØªØ§Ø±ÙŠØ® Ø§Ù„Ù…ØµØ±ÙˆÙ ÙÙŠ Ø§Ù„Ù…Ø³ØªÙ‚Ø¨Ù„. |

All other texts reuse the existing `expenses.*`, `common.*`, `grid.*`, `msg.*` keys.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` after Part 1 | OK **0 errors, 0 warnings** |

### Assumptions made in Phase 8 - Part 1

1. **Expense date cannot be in the future** (an expense is recorded after it happened). The
   dialog limits the picker and the BLL enforces the rule.
2. **The default filter is the current month** (`1st of the month â€¦ today`); "All dates"
   clears both bounds.
3. **Delete is permanent** â€” `Expenses` has no soft-delete column. A confirmation dialog is
   shown and the action is audited.
4. **The period total uses the same filters as the grid** (date range + item search), so the
   number under the grid always matches what is displayed.
5. **No schema change and no new NuGet package** â€” `dbo.Expenses` of Phase 1 was used as is.

---

## Phase 8 - Part 2 - Financial reports, Excel export, printing and GDI+ chart (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `Models/FinancialReport.cs` | `FinancialReport` (period, revenue, charged, outstanding, expenses, net, counts) + `ReportMethodRow`, `ReportDoctorRow`, `ReportDayRow`. |
| `DAL/ReportDAL.cs` | All report SQL: summary aggregate, expenses total, by payment method, by doctor (through the appointment), by day (invoices + expenses merged). Every statement is parameterized and filtered by `ClinicID`; cancelled invoices are always excluded. |
| `BLL/ReportBLL.cs` | Report rules: `ReportsView` / `ReportsExport` permissions, clinic from the session, period normalization / maximum range, status filter, export audit entry. |
| `UI/ReportsControl.cs` | Reports screen: period + status filter, KPI cards, GDI+ bar chart, three grids (by day / method / doctor), export and print buttons. |
| `UI/ReportBarChart.cs` | `ReportBarChart` control + `ReportChartItem`: maroon bars, value axis, grid lines, adaptive labels, RTL-aware texts, custom `OnPaint` (no chart package). |
| `UI/ReportPrinter.cs` | A4 report printer: clinic header, period / status, summary, method / doctor tables, paginated day table, footer with page number; preview and direct print. |
| `UI/KpiCard.cs` | Reusable flat KPI card (muted caption + large maroon value), used by the reports and the dashboard. |
| `Helpers/ReportExcelExporter.cs` | ClosedXML export: Summary, By Day, By Method, By Doctor worksheets, maroon headers, money / date formats, RTL workbooks in Arabic. |

### Files modified

| File | Change |
|---|---|
| `BLL/AuditBLL.cs` | Added `ActionReportExported`. |
| `Helpers/Localization.cs` | Added 21 `reports.*` keys (Arabic + English). |
| `UI/ModuleFactory.cs` | `AppModule.Reports` now returns `new ReportsControl()` instead of the placeholder. |

### Public API created

```csharp
ClinicManagement.DAL.ReportDAL
Task<FinancialReport> GetAsync(int clinicId, DateTime dateFrom, DateTime dateTo, string? status)

ClinicManagement.BLL.ReportBLL
const int MaxRangeDays = 3660;
Task<ServiceResult<FinancialReport>> GetAsync(DateTime? dateFrom, DateTime? dateTo, string? status)
Task<ServiceResult<Clinic>> GetClinicAsync()
Task<ServiceResult> LogExportAsync(FinancialReport? report, string? path)
bool IsValidStatus(string? status)
string CanonicalStatus(string status)
(DateTime From, DateTime To) NormalizeRange(DateTime? dateFrom, DateTime? dateTo)

ClinicManagement.Models
sealed class FinancialReport            // + ByMethod / ByDay / ByDoctor lists, NetIncome, IsEmpty
sealed class ReportMethodRow            // PaymentMethod, Collected, InvoiceCount
sealed class ReportDoctorRow            // DoctorName, Collected, InvoiceCount
sealed class ReportDayRow               // Day, Collected, Expenses, InvoiceCount, Net

ClinicManagement.UI
sealed class ReportsControl : BaseUserControl   // TitleKey = "reports.title"
sealed class KpiCard : Panel                    // Caption, Value, ValueColor, ApplyDirection()
sealed class ReportBarChart : Control           // SetData(IReadOnlyList<ReportChartItem>?, title, emptyText), ItemCount
sealed class ReportChartItem                    // Label, Value
static class ReportPrinter
    PrintDocument BuildDocument(FinancialReport report, Clinic clinic)
    void Preview(FinancialReport report, Clinic clinic, IWin32Window? owner = null)
    bool Print(FinancialReport report, Clinic clinic)
    void DrawReport(Graphics graphics, Rectangle bounds, FinancialReport report, Clinic clinic,
                    int startDayIndex, out int nextDayIndex, int pageNumber = 1)

ClinicManagement.Helpers.ReportExcelExporter
string SuggestedFileName(FinancialReport report)
void Export(FinancialReport report, Clinic? clinic, string path)
```

### Behaviour implemented

* **Revenue definition** â€” total revenue = `SUM(Invoices.AmountPaid)` of the period
  (`QueueDate` between the two bounds), cancelled invoices excluded, exactly like
  `usp_Dashboard`. `TotalCharged`, `Outstanding` (SUM of `Remaining`) and the invoice / patient
  counts come from the same filter. Expenses = `SUM(Expenses.Amount)` on `ExpenseDate` in the
  period; net income = revenue âˆ’ expenses.
* **Status filter** â€” All / Paid / Partial / Unpaid. It narrows the invoice side only
  (expenses have no payment status and stay included); `Cancelled` is not offered because
  cancelled invoices are never part of the revenue.
* **Breakdowns** â€” by payment method (collected + invoice count), by doctor (doctor of the
  linked appointment, walk-in invoices grouped under `reports.noDoctor`) and by day (collected,
  expenses, net, invoice count; the two queries are merged by day and sorted).
* **KPI cards** â€” revenue, expenses, net income (red when negative), outstanding balance and
  invoice count, updated on every generation and on a language switch.
* **Chart** â€” custom GDI+ `ReportBarChart`: maroon bars per day, four value grid lines, value
  labels above the bars when they fit, adaptive day labels for long periods, empty state text,
  RTL text handling. No chart library was added.
* **Excel export** â€” `SaveFileDialog` (suggested name `financial_report_<from>_<to>.xlsx`),
  four worksheets with maroon headers, two-decimal money formats and right-to-left sheets in
  Arabic; the export is audited (`ReportExported`) and the target path is shown on success.
* **Printing** â€” A4 preview (`ReportPrinter`, `PrintPreviewDialog`) with clinic header / logo,
  title, period, status, summary, method and doctor tables and a paginated day table
  (continuation pages repeat a compact header); the configured invoice printer is preselected.
  Arabic pages are mirrored with `StringFormatFlags.DirectionRightToLeft`.
* **Permissions** â€” `ReportsView` for the screen and the data, `ReportsExport` for Excel,
  `PrintDocuments` for printing; the buttons are hidden without the permission and the BLL
  re-checks. A SuperAdmin (no clinic) sees `reports.noClinic`.
* **Errors / async** â€” all database calls are awaited; exceptions are logged and the user gets
  a localized message only.

### Localization keys added (21 keys)

| Key | English | Arabic |
|---|---|---|
| `reports.noClinic` | This account is not attached to a clinicâ€¦ | Ù‡Ø°Ø§ Ø§Ù„Ø­Ø³Ø§Ø¨ ØºÙŠØ± Ù…Ø±ØªØ¨Ø· Ø¨Ø¹ÙŠØ§Ø¯Ø©â€¦ |
| `reports.filterStatus` | Payment status | Ø­Ø§Ù„Ø© Ø§Ù„Ø¯ÙØ¹ |
| `reports.filterAllStatuses` | All payment statuses | ÙƒÙ„ Ø­Ø§Ù„Ø§Øª Ø§Ù„Ø¯ÙØ¹ |
| `reports.generate` | Generate | Ø¹Ø±Ø¶ Ø§Ù„ØªÙ‚Ø±ÙŠØ± |
| `reports.thisMonth` / `thisYear` | This month / This year | Ù‡Ø°Ø§ Ø§Ù„Ø´Ù‡Ø± / Ù‡Ø°Ù‡ Ø§Ù„Ø³Ù†Ø© |
| `reports.chartTitle` | Revenue by day | Ø§Ù„Ø¥ÙŠØ±Ø§Ø¯Ø§Øª Ø­Ø³Ø¨ Ø§Ù„ÙŠÙˆÙ… |
| `reports.chartEmpty` | No revenue to chart for the selected period. | Ù„Ø§ ØªÙˆØ¬Ø¯ Ø¥ÙŠØ±Ø§Ø¯Ø§Øª Ù„Ø±Ø³Ù…Ù‡Ø§ ÙÙŠ Ø§Ù„ÙØªØ±Ø© Ø§Ù„Ù…Ø­Ø¯Ø¯Ø©. |
| `reports.period` | Period: {0} - {1} | Ø§Ù„ÙØªØ±Ø©: {0} - {1} |
| `reports.printTitle` | Financial Report | Ø§Ù„ØªÙ‚Ø±ÙŠØ± Ø§Ù„Ù…Ø§Ù„ÙŠ |
| `reports.pageNumber` | Page {0} | ØµÙØ­Ø© {0} |
| `reports.noDoctor` | (No doctor / walk-in) | (Ø¨Ø¯ÙˆÙ† Ø·Ø¨ÙŠØ¨ / Ø²ÙŠØ§Ø±Ø© Ù…Ø¨Ø§Ø´Ø±Ø©) |
| `reports.moreRows` | ... and {0} more doctor(s)â€¦ | ... Ùˆ{0} Ø·Ø¨ÙŠØ¨Ø§Ù‹ Ø¢Ø®Ø±â€¦ |
| `reports.charged` | Total charged | Ø¥Ø¬Ù…Ø§Ù„ÙŠ Ø§Ù„Ù…Ø³ØªØ­Ù‚ Ø¹Ù„Ù‰ Ø§Ù„ÙÙˆØ§ØªÙŠØ± |
| `reports.excludedCancelled` | Cancelled invoices are excluded from the revenue. | Ù„Ø§ ØªÙØ­ØªØ³Ø¨ Ø§Ù„ÙÙˆØ§ØªÙŠØ± Ø§Ù„Ù…Ù„ØºØ§Ø© Ø¶Ù…Ù† Ø§Ù„Ø¥ÙŠØ±Ø§Ø¯Ø§Øª. |
| `reports.filterHint` | Choose a period and press Generate. | Ø§Ø®ØªØ± Ø§Ù„ÙØªØ±Ø© Ø«Ù… Ø§Ø¶ØºØ· Ø¹Ø±Ø¶ Ø§Ù„ØªÙ‚Ø±ÙŠØ±. |
| `reports.exportDialogFilter` | Excel Workbook (*.xlsx)\|*.xlsx | Ù…Ù„Ù Excel (*.xlsx)\|*.xlsx |
| `reports.exportedTo` | The report was saved to: {0} | ØªÙ… Ø­ÙØ¸ Ø§Ù„ØªÙ‚Ø±ÙŠØ± ÙÙŠ: {0} |
| `reports.validation.rangeTooLong` | The period cannot be longer than {0} days. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø£Ù† ØªØªØ¬Ø§ÙˆØ² Ø§Ù„ÙØªØ±Ø© {0} ÙŠÙˆÙ…Ø§Ù‹. |
| `reports.dateFrom` / `dateTo` | From date / To date | Ù…Ù† ØªØ§Ø±ÙŠØ® / Ø¥Ù„Ù‰ ØªØ§Ø±ÙŠØ® |

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` after Part 2 | OK **0 errors, 0 warnings** |

### Assumptions made in Phase 8 - Part 2

1. **Revenue = collected money**, not invoiced money (`AmountPaid`), which is what a clinic
   actually earns and what `usp_Dashboard` reports. The charged amount and the outstanding
   balance are shown next to it for information.
2. **Doctor attribution** uses the doctor of the appointment linked to the invoice; an invoice
   without an appointment is shown as "no doctor / walk-in" (it has no doctor to attribute).
3. **Expenses are independent of the payment-status filter** (they have no status); they are
   always summed for the period.
4. **Printed doctor table is capped at 12 rows** with a "+N more" line; the Excel export
   always contains every doctor.
5. **The chart uses the day breakdown**; days without invoices or expenses are not invented
   (no zero days), so a sparse period shows only the days that have activity.
6. **The configured invoice printer** (`Application.InvoicePrinter`) is reused for the report,
   like the prescription printer in Phase 7; no new setting and no schema change.
7. **No new NuGet package** â€” ClosedXML was already the allowed Excel package, and the chart /
   printing use `System.Drawing` / `System.Drawing.Printing` from WinForms.

---

## Phase 8 - Part 3 - Dashboard (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `Models/DashboardSnapshot.cs` | One dashboard snapshot: today's patients / revenue / invoices, pending appointments, outstanding balance, month-to-date revenue / expenses / net, `IncludesFinancials`, `FetchedAt`. |
| `DAL/DashboardDAL.cs` | Executes `dbo.usp_Dashboard @ClinicID` and, on the same command, a second parameterized `SELECT` for the month-to-date revenue and expenses (two result sets, one round trip). |
| `BLL/DashboardBLL.cs` | Dashboard rules: `DashboardView` permission, clinic from `Session.ClinicID`, financial values discarded for roles without `DashboardFinancials`. |
| `UI/DashboardControl.cs` | Dashboard screen: KPI cards, "Refresh now", "Auto refresh (60 s)" check box, last-updated label, SuperAdmin "no clinic" hint. |

### Files modified

| File | Change |
|---|---|
| `UI/ModuleFactory.cs` | `AppModule.Dashboard` now returns `new DashboardControl()` instead of the placeholder. |
| `Helpers/Localization.cs` | Added 2 `dashboard.*` keys (`dashboard.noClinic`, `dashboard.financialHidden`); now **751 unique keys**. |

### Public API created

```csharp
ClinicManagement.DAL.DashboardDAL
Task<DashboardSnapshot> GetAsync(int clinicId)

ClinicManagement.BLL.DashboardBLL
Task<ServiceResult<DashboardSnapshot>> GetAsync()
bool CanSeeFinancials()

ClinicManagement.Models
sealed class DashboardSnapshot
    int TodayPatients, TodayRevenue (decimal), PendingAppointments, TodayInvoices,
        OutstandingAmount, MonthRevenue, MonthExpenses, MonthNetIncome (computed),
        IncludesFinancials (bool), FetchedAt (DateTime)

ClinicManagement.UI
sealed class DashboardControl : BaseUserControl   // TitleKey = "dashboard.title"
    const int AutoRefreshIntervalMs = 60000
```

### Behaviour implemented

* **Data source** â€” the five operational KPIs come from the existing
  `dbo.usp_Dashboard` stored procedure; the month-to-date revenue
  (`SUM(Invoices.AmountPaid)`, cancelled invoices excluded, `QueueDate` from the 1st
  of the month to today) and the month-to-date expenses (`SUM(Expenses.Amount)` on
  `ExpenseDate`, same period) come from a second parameterized `SELECT` executed on
  the same `SqlCommand` (second result set). Month-to-date net income = revenue âˆ’
  expenses; the stored procedure was **not** modified.
* **Roles** â€” every role has `DashboardView` and sees the operational cards (today's
  patients, pending appointments, today's invoices). Only roles with
  `DashboardFinancials` (Doctor / SuperAdmin of a clinic) see today's revenue, the
  outstanding balance and the net income. For a Receptionist the BLL **zeroes** the
  financial fields and sets `IncludesFinancials = false`, so the numbers never reach
  the screen; a muted hint (`dashboard.financialHidden`) explains it.
* **SuperAdmin (no clinic)** â€” `ClinicID` is NULL, so the BLL returns
  `dashboard.noClinic`; the screen shows the localized hint and disables refresh
  instead of querying SQL.
* **Auto refresh** â€” a `System.Windows.Forms.Timer` with a 60 000 ms interval
  (`AutoRefreshIntervalMs`), enabled by default through the localized check box. An
  automatic refresh is silent: a failure is only written to the log (and the last
  good snapshot stays on screen); a manual refresh shows the localized message. The
  timer is stopped while a load is running (no overlapping queries), when the check
  box is cleared or the screen has no clinic, and it is disposed with the control.
* **Last updated** â€” `dashboard.lastUpdated` shows the local time of the snapshot
  (`FetchedAt`, HH:mm).
* **Negative net income** â€” the net card turns red (`UiStyle.Danger`) when the
  month-to-date net income is below zero, maroon otherwise.
* **Language switch** â€” card captions, buttons and check box are re-localized, the
  card flow direction follows RTL / LTR, and the current snapshot is re-rendered
  without a new query.
* **Async / errors** â€” every database call is awaited; exceptions are logged and the
  user only sees a localized message (`msg.dataLoadFailed`). No SQL in the UI.

### Localization keys added (2 keys -> 751 total)

| Key | English | Arabic |
|---|---|---|
| `dashboard.noClinic` | Please select a clinic to see the dashboard. | Ø§Ø®ØªØ± Ø¹ÙŠØ§Ø¯Ø© Ù„Ø¹Ø±Ø¶ Ù„ÙˆØ­Ø© Ø§Ù„ØªØ­ÙƒÙ…. |
| `dashboard.financialHidden` | Financial figures are only shown to doctors. | Ø§Ù„Ø£Ø±Ù‚Ø§Ù… Ø§Ù„Ù…Ø§Ù„ÙŠØ© ØªØ¸Ù‡Ø± Ù„Ù„Ø£Ø·Ø¨Ø§Ø¡ ÙÙ‚Ø·. |

The other texts reuse the existing `dashboard.title`, `dashboard.todayPatients`,
`dashboard.todayRevenue`, `dashboard.pendingAppointments`, `dashboard.todayInvoices`,
`dashboard.outstanding`, `dashboard.monthlyNet`, `dashboard.autoRefresh`,
`dashboard.lastUpdated` and `dashboard.refreshNow` keys.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` after Part 3 | OK **0 errors, 0 warnings** |
| `DashboardDAL` SQL run with `sqlcmd` on `ClinicDB` | OK: `EXEC dbo.usp_Dashboard` returns the 5 KPI columns (TodayPatients, TodayRevenue, PendingAppointments, TodayInvoices, OutstandingAmount) and the second `SELECT` returns MonthRevenue / MonthExpenses on the same connection |
| Localization dictionary scan | OK **751 keys, 0 duplicates** |
| `ModuleFactory` mapping | OK `AppModule.Dashboard` -> `DashboardControl` (no placeholder left for the first module) |

### Assumptions made in Phase 8 - Part 3

1. **`usp_Dashboard` is reused unchanged**; the month-to-date net income is computed by
   the dashboard DAL (a second result set) because the procedure must not be altered
   in this phase and the schema has no monthly summary table.
2. **"This month" means month-to-date** (1st of the current month â€¦ today) for both
   revenue and expenses, so the net income always matches the Financial Reports
   module with the default "This month" period.
3. **The dashboard is read-only** â€” no audit row is written on load or on refresh,
   which keeps the log free of automatic 60-second entries.
4. **The auto-refresh interval is a constant** (`60000 ms`) and the check box is
   checked by default; the value is not persisted in `appsettings.json` (no new
   setting was requested and the configuration file is unchanged).
5. **The Receptionist sees only operational cards**; the financial values are removed
   in the BLL (defence in depth), not merely hidden in the UI.
6. **No schema change and no new NuGet package** â€” the dashboard uses `dbo.Invoices`,
   `dbo.Expenses`, `dbo.Appointments` and the existing procedure only.

---

## Phase 8 - Summary (COMPLETED)

### Screens now real (no more placeholders)

| Module | Screen | Permissions |
|---|---|---|
| Expenses | `ExpensesControl` + `ExpenseForm` | `ExpensesView` / `ExpensesManage` |
| Reports | `ReportsControl` + `ReportBarChart` + `ReportPrinter` + `ReportExcelExporter` | `ReportsView` / `ReportsExport` / `PrintDocuments` |
| Dashboard | `DashboardControl` | `DashboardView` / `DashboardFinancials` |

`ModuleFactory` now creates: Dashboard, Patients, Appointments, DailyQueue, Billing,
Prescriptions, Medicines, PatientFiles, Expenses, Reports, Clinics, Users. Only
Settings, Audit Log and Backup still fall back to the localized placeholder.

### Files added in Phase 8 (16)

`DAL/ExpenseDAL.cs`, `BLL/ExpenseBLL.cs`, `UI/ExpensesControl.cs`, `UI/ExpenseForm.cs`,
`Models/FinancialReport.cs`, `DAL/ReportDAL.cs`, `BLL/ReportBLL.cs`,
`UI/ReportsControl.cs`, `UI/ReportBarChart.cs`, `UI/ReportPrinter.cs`, `UI/KpiCard.cs`,
`Helpers/ReportExcelExporter.cs`, `Models/DashboardSnapshot.cs`,
`DAL/DashboardDAL.cs`, `BLL/DashboardBLL.cs`, `UI/DashboardControl.cs`.

### Files modified in Phase 8 (3)

`BLL/AuditBLL.cs` (`ActionExpenseCreated` / `ActionExpenseUpdated` /
`ActionExpenseDeleted` / `ActionReportExported`), `Helpers/Localization.cs` (+38 keys:
15 expenses, 21 reports, 2 dashboard), `UI/ModuleFactory.cs` (three new mappings).

### Totals

* `dotnet build`: **0 errors, 0 warnings** after every part.
* Localization: **751 keys** (Arabic + English), no duplicates.
* Audit actions added: `AuditBLL.ActionExpenseCreated`, `ActionExpenseUpdated`,
  `ActionExpenseDeleted`, `ActionReportExported`.
* No schema change, no new stored procedure and no new NuGet package.


---

## Phase 9 - Part 1 - Settings screen and audit log viewer (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `Models/AuditLogEntry.cs` | One `dbo.AuditLog` row + the joined clinic / user names (typed model for the viewer). |
| `DAL/SettingsDAL.cs` | Reads / updates the clinic information of the session clinic (`WHERE ClinicID = @ClinicID`), parameterized. |
| `BLL/SettingsBLL.cs` | Settings rules: `SettingsManage` permission, clinic always from `Session.ClinicID`, validation (name uniqueness, max lengths, printer names, backup folder), persistence of `appsettings.json`, audit logging. |
| `UI/SettingsControl.cs` | Settings screen: clinic card (name, address, phone, logo), language + printer card, backup card (SuperAdmin), save bar. |
| `UI/AuditLogControl.cs` | Audit log viewer: paged grid, from / to dates, action filter, debounced search, pager, localized action names. |

### Files modified

| File | Change |
|---|---|
| `DAL/AuditLogDAL.cs` | Added `GetPageAsync` (paged, filtered, clinic-scoped or whole log for a SuperAdmin) and `GetActionsAsync` (distinct actions for the filter combo); `InsertAsync` / `GetRecentAsync` unchanged. |
| `BLL/AuditBLL.cs` | Added `GetPageAsync`, `GetActionsAsync`, `GetActionDisplayName`, `PageSize = 100`, `MaxSearchLength = 150` and the new action constants `ActionSettingsUpdated`, `ActionBackupCreated`, `ActionDatabaseRestored` (Part 2). |
| `Helpers/AppConfig.cs` | Added `ApplyApplicationSettings(ApplicationSettings)` (saves language, printers, A4 flag, backup settings). |
| `Helpers/Localization.cs` | Added the Phase 9 keys (settings / audit + `audit.action.*` labels + Phase 9 backup and error-handler keys). |
| `UI/ModuleFactory.cs` | `AppModule.Settings` -> `SettingsControl`, `AppModule.AuditLog` -> `AuditLogControl`. |
| `PROGRESS.md` | This section. |

### Public API created

```csharp
ClinicManagement.Models.AuditLogEntry
    long LogID; int? ClinicID; string? ClinicName; int? UserID; string? Username;
    string Action; string? TableName; int? RecordID; string? Details; DateTime LogDate;

ClinicManagement.DAL.SettingsDAL
    Task<Clinic?> GetClinicAsync(int clinicId)
    Task<int>     UpdateClinicInfoAsync(Clinic clinic)

ClinicManagement.DAL.AuditLogDAL
    Task<PagedResult<AuditLogEntry>> GetPageAsync(int? clinicId, DateTime? fromDate, DateTime? toDate,
        string? action, string? search, int pageNumber, int pageSize)
    Task<List<string>> GetActionsAsync(int? clinicId)

ClinicManagement.BLL.SettingsBLL
    const int MaxLogoPathLength = 500; MaxPrinterNameLength = 200; MaxBackupFolderLength = 500;
    Task<ServiceResult<Clinic?>> GetClinicAsync()
    Task<ServiceResult<Clinic>>  SaveClinicAsync(Clinic clinic)
    ApplicationSettings GetApplicationSettings()
    Task<ServiceResult> SaveApplicationAsync(ApplicationSettings settings)
    ServiceResult ValidateClinic(Clinic clinic)
    ServiceResult ValidateApplication(ApplicationSettings settings)

ClinicManagement.BLL.AuditBLL (additions)
    const int PageSize = 100; MaxSearchLength = 150;
    const string ActionSettingsUpdated / ActionBackupCreated / ActionDatabaseRestored;
    Task<ServiceResult<PagedResult<AuditLogEntry>>> GetPageAsync(DateTime? dateFrom, DateTime? dateTo,
        string? action, string? search, int pageNumber)
    Task<ServiceResult<List<string>>> GetActionsAsync()
    string GetActionDisplayName(string? action)

ClinicManagement.UI
    sealed class SettingsControl : BaseUserControl   // TitleKey = "settings.title"
    sealed class AuditLogControl : BaseUserControl   // TitleKey = "audit.title"
```

### Behaviour implemented

* **Settings screen** â€” three cards: clinic information (name, address, phone, logo with a
  file picker and a hint), language + printing (Arabic / English combo, invoice and receipt
  printer combos filled from the Windows print queue on a background thread, A4 check box,
  "Reload printers") and backup (automatic backup on exit + folder, SuperAdmin only).
  The language is applied immediately on save (no restart) and every open screen re-localizes.
* **Clinic scoping** â€” the clinic is always `Session.ClinicID`; `SettingsBLL` overwrites the
  form value, so the screen can never edit another clinic. A SuperAdmin (no clinic) sees the
  localized hint and can still edit the application preferences.
* **Validation** â€” required + unique clinic name (reuses `Clinics` unique index through
  `ClinicDAL.NameExistsAsync`), max lengths, known language, printer name length, backup folder
  required when automatic backup is on and the folder is created / verified.
* **Audit log viewer** â€” 100 rows per page (`OFFSET / FETCH`), from / to checkable dates
  (default last 30 days, "All dates" clears both), action filter built from the distinct actions
  of the log, debounced search over user / action / table / details. A clinic user only sees his
  clinic; a SuperAdmin sees the whole log and an extra clinic column.
* **Localized actions** â€” the stored action identifiers are translated with
  `audit.action.<Action>` keys; an unknown action is shown as stored, so nothing is hidden.
* **RTL / language** â€” every text comes from `L.T(...)`, the screens use `BaseUserControl`
  (`Localization.ApplyRtl`), alignments follow `L.IsRtl`, and both screens rebuild their
  localized combos / headers on a language switch without losing the selection.
* **Async** â€” every database call is awaited through `RunSafeAsync`; the printer enumeration
  runs in `Task.Run`, so no blocking call reaches the UI thread.

### Localization keys added in Phase 9 (so far)

`settings.noClinic`, `settings.languageHint`, `settings.printersHint`,
`settings.systemDefaultPrinter`, `settings.folderBrowse`, `settings.logoHint`,
`settings.backupHint`, `settings.backupFolderRequired`, `settings.invalidFolder`,
`settings.invalidLanguage`, `settings.reloadPrinters`, `settings.clinicSaved`,
`settings.applicationSaved`; `audit.dateFrom`, `audit.dateTo`, `audit.allActions`,
`audit.searchPlaceholder`, `audit.pageSizeHint`, `audit.filterHint`, `audit.system`,
`audit.time`, `audit.recordNumber`, 40 `audit.action.*` labels; `backup.*` extras and
`msg.unexpectedErrorHint`, `msg.errorRestart`, `msg.errorContinue` (used in Part 2).

### Assumptions made in Phase 9 - Part 1

1. **One settings screen for both roles** â€” a Doctor edits his own clinic + preferences, a
   SuperAdmin (no clinic) edits only the application preferences. The backup card is visible
   only with `BackupRestore` (SuperAdmin).
2. **The clinic name may be changed** by a Doctor through the settings screen; the unique index
   is checked first and the error is localized like the clinics screen.
3. **The logo is a path, not a copy** of the file (the Phase 1 schema stores `LogoPath`); the
   logo file must stay accessible to the printing code.
4. **Printer names** are plain strings stored in `appsettings.json`; an empty value means
   "Windows default printer" and a saved printer that is no longer installed stays selectable.
5. **Language persists on save** (`appsettings.json`), not on every keystroke; the combo shows
   the saved language, not the language of the current session.
6. **Audit viewer default period** is the last 30 days to keep the first query small; "All
   dates" clears both bounds and the pager still limits the rows per page.
7. **No schema change and no new NuGet package** â€” the Phase 1 `AuditLog` / `Clinics` tables and
   the existing `appsettings.json` sections are used as they are.

---

## Phase 9 - Part 2 - Backup / restore + global error handler (COMPLETED)

Build: `dotnet build` â†’ **0 errors, 0 warnings**.

### Files created

```
ClinicManagement/Models/BackupFileInfo.cs        public sealed class BackupFileInfo
ClinicManagement/DAL/BackupDAL.cs                public static class BackupDAL
ClinicManagement/BLL/BackupBLL.cs                public static class BackupBLL
ClinicManagement/UI/BackupControl.cs             public sealed class BackupControl : BaseUserControl
ClinicManagement/UI/RestoreDatabaseForm.cs       public sealed class RestoreDatabaseForm : Form
ClinicManagement/UI/BackupProgressForm.cs        public sealed class BackupProgressForm : Form
ClinicManagement/Helpers/GlobalErrorHandler.cs   public static class GlobalErrorHandler
```

### Files changed

```
Program.cs                    GlobalErrorHandler.Install() replaces the local handlers
Helpers/Localization.cs       backup.iUnderstand, backup.serverPathHint (+ Part 2 error keys)
Helpers/AppConfig.cs          ApplyApplicationSettings(ApplicationSettings)
UI/ModuleFactory.cs           AppModule.Backup â†’ new BackupControl()
UI/MainForm.cs                automatic backup on exit in OnFormClosing (+ _autoBackupDone guard)
```

### Public API

```csharp
ClinicManagement.Models.BackupFileInfo
    string FilePath; string FileName; long SizeBytes; DateTime CreatedUtc;
    string SizeText { get; }              // from BackupBLL.FormatSize

ClinicManagement.DAL.BackupDAL
    Task BackupAsync(string databaseName, string filePath)
    Task RestoreAsync(string databaseName, string filePath)

ClinicManagement.BLL.BackupBLL
    const string BackupExtension = ".bak"; const string FileNamePrefix = "ClinicMS_";
    string DefaultFolder { get; }
    string GetDatabaseName()
    string GetBackupFolder()
    bool IsBackupFile(string? path)
    string BuildBackupFilePath(string folder, DateTime? when = null)
    string FormatSize(long bytes)
    Task<List<BackupFileInfo>> GetBackupFilesAsync(string? folder)
    Task<ServiceResult<string>> CreateBackupAsync(string? folder)
    Task<ServiceResult> RestoreAsync(string? filePath)
    ServiceResult SetBackupFolder(string? folder)
    Task<ServiceResult<string>> RunAutoBackupOnExitAsync()

ClinicManagement.Helpers.GlobalErrorHandler
    void Install()
    void Handle(Exception? exception, bool fatal = false)

ClinicManagement.UI.BackupProgressForm
    ServiceResult<string>? Result { get; }
    static ServiceResult<string> Run(IWin32Window? owner)

ClinicManagement.UI.RestoreDatabaseForm
    RestoreDatabaseForm(BackupFileInfo file)
```

### Behaviour implemented

* **Backup card** â€” current folder, "Browse", "Open Folder", "Backup Now", file list
  (`FileName` / `Size` / `Created`), refresh and restore. The list is loaded on a background
  thread; a missing folder shows an empty list, not an error.
* **Create backup** â€” `BACKUP DATABASE @Database TO DISK = @Path WITH FORMAT, INIT, CHECKSUM,
  STATS = 10` through `Microsoft.Data.SqlClient` parameters (the database name is read from the
  configured connection string and validated, the path is a parameter). The file name is
  `ClinicMS_<database>_yyyyMMdd_HHmmss.bak`; an audit entry (`BackupCreated`) is written.
* **Restore** â€” SuperAdmin only (`BackupRestore`), button opens `RestoreDatabaseForm`, which
  repeats the warning, requires the "I understand..." check box and a second confirmation
  before running. `RESTORE DATABASE @Database FROM DISK = @Path WITH REPLACE, RECOVERY` runs on
  a connection to `master`, preceded by `ALTER DATABASE ... SET SINGLE_USER WITH ROLLBACK
  IMMEDIATE` and followed by `SET MULTI_USER` in `finally`; `SqlConnection.ClearAllPools()` is
  called before and after because the application database is in use. On success the audit
  entry `DatabaseRestored` is written, the user is told to restart and the application exits
  (`Application.Exit()`), since the data files changed under the open connection.
* **Automatic backup on exit** â€” when `AutoBackupOnExit` is enabled and a folder is configured
  (default folder otherwise), `MainForm.OnFormClosing` cancels the first close, shows the modal
  `BackupProgressForm` (marquee bar, backup awaited on a background thread), then closes again.
  A one-shot `_autoBackupDone` flag prevents re-entry and a logout never triggers it. A failed or
  skipped backup is logged; it never blocks the exit.
* **Folder persistence** â€” `BackupBLL.SetBackupFolder` validates / creates the folder and saves
  it with `AppConfig.ApplyApplicationSettings`, so the settings screen and the backup screen stay
  in sync.
* **Global error handler** â€” `GlobalErrorHandler.Install()` registers
  `Application.ThreadException`, `AppDomain.CurrentDomain.UnhandledException` and
  `TaskScheduler.UnobservedTaskException` once. Every exception is fully logged; the user sees a
  single localized message (with the log file path and a "continue / restart" hint, or the
  specific "no permission" text), never a stack trace. A re-entrancy guard prevents dialog loops.
  `Program.Main` keeps a `fatal: true` call for the outer login loop.

### Localization keys added in Phase 9 - Part 2

`backup.iUnderstand`, `backup.serverPathHint` (the remaining `backup.*` and `msg.*` keys were
already added together with Part 1).

### Assumptions made in Phase 9 - Part 2

1. **The backup folder is a server-side path** (the SQL Server service account must be able to
   write to it). The screen states this in `backup.serverPathHint`; a UNC path shared with the
   server account also works. No file copy to the client is performed.
2. **Restore is destructive by design** and therefore SuperAdmin-only, with two confirmations.
   The application closes itself after a successful restore; other connected clients are only
   warned by the message (`backup.confirmAgain`).
3. **The automatic backup runs without a permission check** â€” it is the configured maintenance
   task of the installation, and the person closing the window may be any role. It only runs
   when a SuperAdmin enabled it in the settings.
4. **The automatic backup is skipped on logout** (`LogoutRequested`) and on Windows shutdown
   (only `CloseReason.UserClosing` is handled), so it never delays a forced shutdown.
5. **No schema change** â€” backups, restores and log entries use the existing database and the
   `AuditLog` table.

---

## Phase 9 - Part 3 - Whole-project security / quality review (COMPLETED)

Method: `grep` over `DAL`, `BLL`, `UI`, `Helpers` plus two small scripts:

* compare every literal `L.T("...")` key used in code with the keys defined in
  `Localization.Seed` (and detect duplicates),
* check that every seed entry has exactly three quoted parts (key + English + Arabic).

Build after the fixes: **0 errors, 0 warnings**.

### Findings and fixes

1. **Hard-coded file-dialog filters** â€” `ClinicEditForm` (logo) and `SettingsControl` (logo)
   used English filter strings. Added `common.imageFilter` (English + Arabic) and both dialogs
   now use `L.T("common.imageFilter")`.
2. **Two missing localization keys** â€” `reports.summary` (Excel sheet name / print section) and
   `reports.paymentStatus` (Excel export label) were used but never defined; the dictionary
   fallback would have shown the raw key. Both added next to the other `reports.*` keys.
   Result after the fix: **534 distinct keys used, 845 defined, 0 missing, 0 duplicates**.
3. **SQL review (clinical tables + ClinicID)** â€” every statement on `Patients`, `Appointments`,
   `Prescriptions`, `PatientFiles`, `Invoices`, `Expenses`, `Users` (list / management) and
   `AuditLog` filters by `@ClinicID`, and the value always comes from `Session.ClinicID`
   (`BLL.TryGetClinicId` â†’ `Session.ClinicID ?? 0`, so a SuperAdmin can never read or write
   clinical rows). Writes also carry `ClinicID` in the `WHERE` clause, so a forged record id
   from another clinic changes 0 rows. Documented exceptions (by design):
   * `MedicineDAL` â€” the medicine catalogue is global (no `ClinicID` column in the schema),
   * `UserDAL.GetByUsernameAsync` / `GetByIdAsync` and the user maintenance statements by
     `UserID` â€” guarded in `UserBLL` by `PermissionService.CanManageUser` (a Doctor may only
     touch Receptionists of his own clinic; a SuperAdmin may touch anyone),
   * `AuditLog` with `@ClinicID = NULL` â€” SuperAdmin only.
4. **Parameterization** â€” every command in `DAL` is parameterized. The only concatenated text
   is `ALTER DATABASE <name> SET ...` in `BackupDAL`, where the database name is validated with
   `^[A-Za-z_][A-Za-z0-9_]{0,127}$` first (identifiers cannot be parameters); `BACKUP` /
   `RESTORE` use `@Database` / `@Path`.
5. **No SQL in the UI** â€” grep for `SELECT` / `INSERT` / `SqlConnection` / `SqlCommand` in
   `UI` returns nothing.
6. **No blocking calls on the UI thread** â€” no `.Result`, `.Wait()`, `Thread.Sleep` or
   `DoEvents` in `BLL` / `UI`. The only synchronous waits are in `Program` *before* the message
   loop (`Db.TestConnection` at startup and the first-run check), where there is no window to
   freeze; `Task.Run` is used only for printer enumeration and file-system listing.
7. **UI texts** â€” no `Text = "..."`, `HeaderText = "..."` or `MessageBox.Show("...")` literals
   remain; the leftover English strings are comments, property / column names, the neutral
   `"#"` column and the technical default `"ClinicDB"` in the connection dialog.
8. **RTL** â€” every `Form` calls `Localization.ApplyRtl(this)` (recursive `RightToLeft` +
   `RightToLeftLayout`), every screen inherits `BaseUserControl`, the side navigation and the
   header labels are re-docked / re-aligned on `LanguageChanged`, and all message boxes pass
   `RtlReading | RightAlign` in Arabic.
9. **Security spot checks** â€” PBKDF2-SHA256 with 150 000 iterations, 32-byte random salt and
   `CryptographicOperations.FixedTimeEquals`; lockout after 5 attempts for 5 minutes; passwords
   never logged; roles mapped to permissions in `PermissionService` only; login success /
   failure / lockout, prescription allergy overrides, invoice and expense changes, settings,
   backup and restore are audited.
10. **Error handling** â€” all async UI work goes through `RunSafeAsync` / `ShowUnexpectedError`
    (logged + localized), and the three global handlers installed by `GlobalErrorHandler` catch
    anything that escapes; no empty `catch` blocks were found.

### Assumptions made in Phase 9 - Part 3

1. The global medicine catalogue (`EgyptianMedicines`) is intentionally shared by every clinic,
   as defined in Phase 1.
2. Startup connection testing stays synchronous because it runs before `Application.Run`; the
   15-second timeout is bounded and no screen is visible yet.
3. `PrescriptionItems` has no `ClinicID` column (fixed schema); its rows are only reachable
   through a prescription that is itself clinic-scoped, and inserts use the parent id created
   in the same transaction.

---

## Phase 9 - Part 4 - Deployment guide (COMPLETED)

Build after this part: `dotnet build` â†’ **0 errors, 0 warnings**.

### Files created

```
ClinicManagement/DEPLOYMENT.md
```

### Contents of DEPLOYMENT.md

1. What gets deployed (application + `Database\01_CreateDatabase.sql` + per-PC
   `appsettings.json` + server-side backup folder + `Logs\`).
2. Requirements (SQL Server 2019+/Express, .NET 8 Desktop Runtime or self-contained,
   Windows 10/11, printers).
3. Database creation with `sqlcmd` / SSMS, the idempotent script, and a least-privilege
   `ClinicApp` login with the extra rights needed for backup / restore.
4. `dotnet publish` commands (self-contained single file and framework-dependent) and the
   resulting folder layout.
5. Per-PC installation (`C:\ClinicMS`, write access for `appsettings.json` and `Logs`).
6. Full `appsettings.json` reference table (connection, language, printers, A4, auto-backup,
   backup folder).
7. Multi-PC / multi-clinic setup and network checklist (TCP 1433, Browser service, SQL auth
   mode).
8. First start: connection window, SuperAdmin first-run password setup, clinic / user creation.
9. Language, printers and settings behaviour.
10. Backup and restore: server-side folder, `icacls` for `NT SERVICE\MSSQLSERVER` /
    `NT SERVICE\MSSQL$SQLEXPRESS`, manual backup, automatic backup on exit, the in-app restore
    steps and an equivalent manual T-SQL restore.
11. Logs and diagnostics (`Logs\yyyy-MM-dd.log`, audit log).
12. Updating the application (keep `appsettings.json`).
13. Security checklist (PBKDF2, lockout, roles, clinic isolation, backup folder ACLs,
    LAN-only SQL Server).
14. Troubleshooting table (connection, lockout, backup access denied, restore in use, printers,
    Excel export, restore restart).
15. Quick reference commands and the default seed account.

### Phase 9 totals

| Item | Count |
|------|-------|
| New files (Part 1-4) | `Models/AuditLogEntry.cs`, `Models/BackupFileInfo.cs`, `DAL/SettingsDAL.cs`, `DAL/BackupDAL.cs`, `BLL/SettingsBLL.cs`, `BLL/BackupBLL.cs`, `UI/SettingsControl.cs`, `UI/AuditLogControl.cs`, `UI/BackupControl.cs`, `UI/RestoreDatabaseForm.cs`, `UI/BackupProgressForm.cs`, `Helpers/GlobalErrorHandler.cs`, `DEPLOYMENT.md` (13) |
| Modified files | `DAL/AuditLogDAL.cs`, `BLL/AuditBLL.cs`, `Helpers/AppConfig.cs`, `Helpers/Localization.cs`, `UI/ModuleFactory.cs`, `UI/MainForm.cs`, `UI/ClinicEditForm.cs`, `UI/RestoreDatabaseForm.cs`, `Program.cs` |
| Localization keys added | ~55 (`settings.*`, `audit.*`, `backup.*`, `msg.*`, `common.imageFilter`, `reports.summary`, `reports.paymentStatus`) |
| Database schema changes | none (Phase 1 schema used as-is) |
| NuGet packages added | none |

### Final verification

* `dotnet build` - **0 errors, 0 warnings**.
* All literal `L.T(...)` keys exist in the dictionary (534 used / 845 defined, no duplicates).
* No SQL outside `DAL`; all clinical statements filtered by `ClinicID`; every command
  parameterized (only the validated `ALTER DATABASE` identifier is concatenated).
* No blocking calls on the UI thread inside the running message loop.

---

## Phase 10 - Modern UI: rounded controls and per-user themes (COMPLETED)

UI-only phase: no business rule, no SQL statement and no public member of an existing
class changed name. Every screen keeps its logic; only the painting, the button type and a
new theme preference were added.

### Files created

| File | Purpose |
|---|---|
| `Helpers/Theme.cs` | `Theme` value object (11 required colours + derived shades), `ColorMix` colour maths (mix / lighten / darken / WCAG luminance + contrast), `ThemePresets` with the five built-in themes and `Resolve` / `NormalizeKey` / `IsKnown` / `IsSame`. |
| `Helpers/RoundedButton.cs` | `ButtonVisualRole` enum and `RoundedButton : Button`: flat anti-aliased rounded corner painting, hover / pressed / focused states, DPI-scaled radius, RTL-aware text and image, role colours read from `UiStyle.CurrentTheme` so a theme switch repaints immediately. |
| `UI/ThemePickerControl.cs` | One card per theme (palette preview + localized name + highlighted selected border) in a wrapping flow; raises `ThemeSelected`; `SetSelectedKey`, `ApplyLanguage`, `ApplyTheme`. |
| `Database/02_AddUserThemeKey.sql` | Idempotent `ALTER TABLE dbo.Users ADD ThemeKey NVARCHAR(30) NULL`, default constraint `DF_Users_ThemeKey` = `'Green'`, check constraint `CK_Users_ThemeKey` for the five keys, backfill of existing rows. |

### Files modified

| File | Change |
|---|---|
| `Helpers/UiStyle.cs` | Rewritten around `Theme`. New theme API (`CurrentTheme`, `CurrentThemeKey`, `Themes`, `ThemeChanged`, `SetTheme`, `ReapplyTheme`, `ReapplyThemeOnOpenForms`), rounded helpers (`CreateRoundedPath`, `CreateRoundedRegion`, `CreateThemePreview`, `GetParentBackColor`, `CardCornerRadius`), theme-driven colour properties, rounded cards in `StyleCard`, themed `StyleGrid`, and every button style now sets a `ButtonVisualRole`. |
| `UI/MainForm.cs` | Header / navigation use the theme colours; header buttons are `RoundedButton`s with roles; the selected navigation entry is highlighted with `RoundedButton.IsSelected`; user / clinic caption uses `HeaderTextMuted`. |
| `UI/KpiCard.cs` | Paints its own rounded, anti-aliased card (`BorderStyle.None`, theme surface + border). |
| `UI/SettingsControl.cs` | New "Appearance" card with the theme picker as the first body row (clinic / theme / application / backup); selection loaded from `Session.CurrentUser.ThemeKey`, applied and saved on click. |
| `UI/*.cs` (all screens) | Every `new Button` (166 occurrences) replaced by `new RoundedButton`; no other change to those files. |
| `Helpers/Localization.cs` | Theme / picker / audit keys (see below). |
| `Models/User.cs` | `string? ThemeKey` property. |
| `DAL/UserDAL.cs` | `ThemeKey` added to the select list, the placeholder-SuperAdmin query and `Map`; `UpdateThemeKeyAsync(int userId, string? themeKey)`; `InsertAsync` writes the normalized key. |
| `BLL/AuthBLL.cs` | `UiStyle.SetTheme(user.ThemeKey)` right after `Session.SignIn(user)` - the saved theme is applied before the shell opens. |
| `BLL/SettingsBLL.cs` | `SaveThemeAsync(string? themeKey)`: session check, key validation, DAL update, session sync, `UiStyle.SetTheme`, audit entry. |
| `BLL/AuditBLL.cs` | `ActionThemeChanged = "ThemeChanged"`. |

### Theme palettes

| Theme | Nav / header | Primary (buttons, grid header) | Accent | Surface | Text | Text on primary |
|---|---|---|---|---|---|---|
| Green (default) | `#051F20` | `#163832` | `#235347` | `#8EB69B` | `#DAF1DE` | white |
| Graphite | `#0B0B0B` | `#333333` | `#6B6B6B` | `#D9D9D9` | `#FFFFFF` | white |
| Teal | `#05161A` | `#0C7075` | `#0F969C` | `#6DA5C0` | `#294D61` | white |
| Slate | `#06141B` | `#253745` | `#4A5C6A` | `#9BA8AB` | `#CCD0CF` | white |
| Burgundy | `#800021` | `#C2185B` | `#C24366` | `#FF69B4` | `#FFE4D8` | white |

The dark shades drive navigation / header, the mid shade drives primary buttons and the
grid header, the light shades drive the page background, cards and alternate rows. The
text colours are contrast-checked at construction time (the text colour is darkened or
lightened until the WCAG contrast against its background is at least 4.5:1).

### Public API added

```csharp
// Helpers/Theme.cs
public sealed class Theme
{
    public Color Background { get; }  public Color Surface { get; }   public Color Primary { get; }
    public Color PrimaryDark { get; } public Color Accent { get; }    public Color Text { get; }
    public Color TextOnPrimary { get; } public Color GridHeader { get; } public Color GridAlternateRow { get; }
    public Color Border { get; }      public Color CardBackground { get; } public Color HeaderBackground { get; }
    public Color NavBackground { get; } public Color NavHover { get; } public Color NavPressed { get; }
    public Color NavText { get; }     public Color NavTextMuted { get; } public Color PrimaryLight { get; }
    public Color PrimarySoft { get; } public Color TextMuted { get; }  public Color GridLine { get; }
    public Color GridSelectionBack { get; } public Color GridSelectionFore { get; }
    public Color Danger { get; }      public Color DangerLight { get; }
    public Color Success { get; }     public Color Warning { get; }
    public string Key { get; }        public string DisplayKey { get; }   // "theme.green"
}

public static class ColorMix
{
    public static Color Mix(Color from, Color to, double t);
    public static Color Lighten(Color color, double amount);
    public static Color Darken(Color color, double amount);
    public static double Luminance(Color color);
    public static bool IsNearlyWhite(Color color, double threshold = 0.94);
    public static double Contrast(Color a, Color b);
}

public static class ThemePresets
{
    public static IReadOnlyList<Theme> All { get; }      // Green, Graphite, Teal, Slate, Burgundy
    public static Theme Default { get; }                 // Green
    public static bool IsKnown(string? key);
    public static Theme Resolve(string? key);
    public static string NormalizeKey(string? key);
    public static bool IsSame(string? first, string? second);
}

// Helpers/RoundedButton.cs
public enum ButtonVisualRole { Primary, Secondary, Danger, Nav, Link }

public class RoundedButton : Button
{
    public const int DefaultCornerRadius = 9;
    public int CornerRadius { get; set; }
    public ButtonVisualRole Role { get; set; }
    public bool IsSelected { get; set; }
    public bool HasCustomFill { get; }
    public void ClearCustomFill();
}

// Helpers/UiStyle.cs (theme part)
public static Theme CurrentTheme { get; }
public static string CurrentThemeKey { get; }
public static IReadOnlyList<Theme> Themes { get; }
public static event EventHandler? ThemeChanged;
public static void SetTheme(string? key);
public static void ReapplyTheme(Control? root);
public static void ReapplyThemeOnOpenForms();
public static GraphicsPath CreateRoundedPath(Rectangle bounds, int radius);
public static Region CreateRoundedRegion(Rectangle bounds, int radius);
public static Color GetParentBackColor(Control? control);
public static Bitmap CreateThemePreview(Theme theme, Size size);
public const int CardCornerRadius = 12;

// BLL
public static Task<ServiceResult> SettingsBLL.SaveThemeAsync(string? themeKey);
public static Task<int> UserDAL.UpdateThemeKeyAsync(int userId, string? themeKey);
```

The old `UiStyle.Maroon*` / `UiStyle.White` members are kept as properties that read the
current theme, so no existing call site had to change.

### Localization keys added

| Key | English | Arabic |
|---|---|---|
| `theme.green` | Green | Ø£Ø®Ø¶Ø± |
| `theme.graphite` | Graphite | Ø¬Ø±Ø§ÙÙŠØª |
| `theme.teal` | Teal | ØªØ±ÙƒÙˆØ§Ø²ÙŠ |
| `theme.slate` | Slate | Ø£Ø±Ø¯ÙˆØ§Ø²ÙŠ |
| `theme.burgundy` | Burgundy | Ø¹Ù†Ø§Ø¨ÙŠ |
| `settings.themeSection` | Appearance | Ø§Ù„Ù…Ø¸Ù‡Ø± |
| `settings.theme` | Theme | Ù…Ø¸Ù‡Ø± Ø§Ù„ÙˆØ§Ø¬Ù‡Ø© |
| `settings.themeHint` | The theme is applied immediately and saved to your account. | ÙŠÙØ·Ø¨ÙŽÙ‘Ù‚ Ø§Ù„Ù…Ø¸Ù‡Ø± ÙÙˆØ±Ø§Ù‹ ÙˆÙŠÙØ­ÙØ¸ Ù„Ø­Ø³Ø§Ø¨Ùƒ. |
| `settings.themeSaved` | Theme saved. | ØªÙ… Ø­ÙØ¸ Ø§Ù„Ù…Ø¸Ù‡Ø±. |
| `settings.invalidTheme` | Unknown theme. | Ù…Ø¸Ù‡Ø± ØºÙŠØ± Ù…Ø¹Ø±ÙˆÙ. |
| `msg.sessionExpired` | The session has expired. Please sign in again. | Ø§Ù†ØªÙ‡Øª Ø§Ù„Ø¬Ù„Ø³Ø©. ÙŠØ±Ø¬Ù‰ ØªØ³Ø¬ÙŠÙ„ Ø§Ù„Ø¯Ø®ÙˆÙ„ Ù…Ø±Ø© Ø£Ø®Ø±Ù‰. |
| `audit.action.ThemeChanged` | Theme changed | ØªØºÙŠÙŠØ± Ù…Ø¸Ù‡Ø± Ø§Ù„ÙˆØ§Ø¬Ù‡Ø© |

### Database

`Database/02_AddUserThemeKey.sql` was executed on the local instance
(`sqlcmd -S . -E -C -I -b -f 65001 -i "Database\02_AddUserThemeKey.sql"`):

* column `Users.ThemeKey NVARCHAR(30) NULL` added,
* default constraint `DF_Users_ThemeKey` = `'Green'`,
* check constraint `CK_Users_ThemeKey` limited to the five theme keys (NULL allowed),
* existing users backfilled to `Green` (3 rows).

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (project) | OK **0 errors, 0 warnings** |
| `dotnet build -t:Rebuild` | OK **0 errors, 0 warnings** |
| Localization scan | 540 literal keys used, all defined; 852 seed keys, no duplicates |
| Theme switch on an open form (harness) | All five themes repaint header, navigation, cards, grid, buttons without reopening the form |
| Contrast, primary vs text-on-primary | 12.76 / 12.63 / 5.85 / 12.27 / 5.87 (Green / Graphite / Teal / Slate / Burgundy) - all above 4.5:1 |
| Contrast, background vs text | 17.04 / 18.64 / 13.93 / 17.68 / 11.60 - all above 4.5:1 |
| RTL (Arabic) render | Header, navigation (right side), grid columns, buttons and theme tiles all mirror correctly |
| Theme picker at 1024 px window width | Wraps to two rows (544 x 212) inside the card, no clipping, no horizontal scrollbar; one row (800 x 106) from 1280 px |
| Theme round-trip through the DAL (`ClinicDB`) | write `Teal` -> read `Teal`, write `Burgundy` -> read `Burgundy`, original value restored |

The visual harness was a temporary WinForms project outside the solution
(`%TEMP%\opencode\theme-check`) referencing the built `ClinicManagement.dll`; it renders
screens to PNG and is not part of the delivered application.

### Assumptions made in Phase 10

1. **No git repository** exists in the project folder, so the requested "commit before
   changes" step was skipped (nothing was committed).
2. **`UiStyle.White` stays pure white** (used by inputs and printed reports); the theme tints
   are exposed through `Background`, `CardBackground`, `GridAlternateRow`, etc. This keeps
   the printed headers and the Excel exports unchanged.
3. **The theme is a personal preference**: any signed-in user can change it from Settings
   (not gated by `SettingsManage`), it is stored per user in `Users.ThemeKey`, and it is
   audited as `ThemeChanged`. It is applied on click (not on "Save"), and again right after
   login.
4. **The language is still application-wide** (as in Phase 1-9); only the theme is per user.
5. **Rounded cards use a clipped region** (no AA border blending), while buttons and KPI
   cards are fully custom-painted for smooth corners; this avoids artifacts on scrolling
   panels.
6. **`RoundedButton` treats a `BackColor` assignment as an explicit fill**, so role-styled
   buttons must not be given a `BackColor` (navigation highlighting now uses `IsSelected`).
7. **The theme picker wraps instead of scrolling**: tiles are fixed 150 x 96 and the control
   reports the height needed for the current width, so narrow windows show two rows.
8. **No new NuGet package, no business-logic change**; the phase touched UI painting, the
   user model, the user DAL / BLL and the settings screen only.


## Phase 11 - Patient, queue and grid refinements + "Save Medicine" shortcut (COMPLETED)

Small, targeted changes only: no existing class, method or column was renamed and no
business rule was rewritten. All SQL stayed in the DAL and every new query is parameterized
and filtered by `ClinicID` from `Session.ClinicID` exactly like its neighbours.

### Requested changes

1. **Patient phone number** - the phone box accepts digits only and stops at 11 characters,
   including pasted text; the existing `PatientBLL` validation stays as the backup.
2. **Patient profile history** - visits, prescriptions and invoices are listed newest first.
3. **Patients grid** - the file number is the first column.
4. **Daily queue** - a new "Payment Status" column shows Paid / Partial / Unpaid / No invoice,
   colour-coded and refreshed after any invoice action.
5. **Prescription item dialog** - when the typed medicine is not in `EgyptianMedicines`, a
   "Save Medicine / Ø­ÙØ¸ Ø§Ù„Ø¯ÙˆØ§Ø¡" button saves it to the dictionary.

### Files created

| File | Contents |
|---|---|
| `UI/SaveMedicineForm.cs` | Nested dialog `SaveMedicineForm : Form` with name, optional active ingredient, form and strength. Prefilled from what the doctor already typed; saves through `MedicineBLL.SaveAsync` and never closes `PrescriptionItemForm`. |

### Files modified

| File | Change |
|---|---|
| `Models/Patient.cs` | `PatientNumber => PatientID` (read-only alias, documented as the file number). |
| `Models/Appointment.cs` | `InvoicePaymentStatus`, `HasInvoice`, `InvoicePaymentStatusDisplayKey`. |
| `BLL/PatientBLL.cs` | `public const int MaxPhoneDigits = 11;` |
| `DAL/PatientDAL.cs` | Deterministic newest-first ordering for the profile lists (`AppointmentID DESC`, `PrescriptionID DESC`, `InvoiceID DESC` as tie-breakers). |
| `DAL/AppointmentDAL.cs` | `SelectColumns` now joins the latest non-cancelled invoice through `OUTER APPLY` and returns `inv.PaymentStatus AS InvoicePaymentStatus`; `Map` reads the new column with a DBNull guard. |
| `UI/PatientForm.cs` | `OnPhoneKeyPress` / `OnPhoneTextChanged` guard (digits only, 11 max, selection-aware) with `_sanitizingPhone` re-entrancy flag. |
| `UI/PatientsControl.cs` | New `_colNumber` column bound to `PatientNumber` and placed first; header `patients.fileNumber`. |
| `UI/DailyQueueControl.cs` | Payment column drawn from `Appointment.InvoicePaymentStatus`, cell colour from `InvoiceVisuals.RowBackColor`, and `LoadDataAsync` re-run after `OpenInvoiceAsync` finishes. |
| `UI/PrescriptionItemForm.cs` | `_btnSaveMedicine`, `_lookupVersion`, `ShowSaveMedicineButton`, `OnSaveMedicineClick`; button sits in grid row 11 and is hidden while the typed name matches the dictionary. |
| `Helpers/Localization.cs` | Seven bilingual keys (table below). |

### Public API added

```csharp
// Models/Patient.cs
public int PatientNumber => PatientID;

// Models/Appointment.cs
public string? InvoicePaymentStatus { get; set; }
public bool HasInvoice { get; }
public string InvoicePaymentStatusDisplayKey { get; }

// BLL/PatientBLL.cs
public const int MaxPhoneDigits = 11;

// UI/SaveMedicineForm.cs
public SaveMedicineForm(string? presetName = null, string? presetIngredient = null,
                        string? presetForm = null, string? presetStrength = null);
public Medicine? SavedMedicine { get; private set; }
```

Private members added in the UI: `PrescriptionItemForm._btnSaveMedicine`,
`PrescriptionItemForm._lookupVersion`, `PrescriptionItemForm.ShowSaveMedicineButton(bool)`,
`PrescriptionItemForm.OnSaveMedicineClick(object?, EventArgs)`, `PatientForm.OnPhoneKeyPress`,
`PatientForm.OnPhoneTextChanged`, `PatientForm._sanitizingPhone`,
`DailyQueueControl._colPayment`.

### Localization keys added

| Key | English | Arabic |
|---|---|---|
| `patients.fileNumber` | File No. | Ø±Ù‚Ù… Ø§Ù„Ù…Ù„Ù |
| `queue.paymentStatus` | Payment Status | Ø­Ø§Ù„Ø© Ø§Ù„Ø¯ÙØ¹ |
| `queue.noInvoice` | No invoice | Ø¨Ø¯ÙˆÙ† ÙØ§ØªÙˆØ±Ø© |
| `prescriptions.saveMedicine` | Save Medicine | Ø­ÙØ¸ Ø§Ù„Ø¯ÙˆØ§Ø¡ |
| `prescriptions.saveMedicineTitle` | Save Medicine to Dictionary | Ø­ÙØ¸ Ø§Ù„Ø¯ÙˆØ§Ø¡ ÙÙŠ Ø¯Ù„ÙŠÙ„ Ø§Ù„Ø£Ø¯ÙˆÙŠØ© |
| `prescriptions.saveMedicineHint` | This medicine is not in the dictionary. Press Save Medicine to add it. | Ù‡Ø°Ø§ Ø§Ù„Ø¯ÙˆØ§Ø¡ ØºÙŠØ± Ù…ÙˆØ¬ÙˆØ¯ ÙÙŠ Ø§Ù„Ø¯Ù„ÙŠÙ„. Ø§Ø¶ØºØ· Ø­ÙØ¸ Ø§Ù„Ø¯ÙˆØ§Ø¡ Ù„Ø¥Ø¶Ø§ÙØªÙ‡. |
| `prescriptions.medicineSaved` | The medicine was saved to the dictionary. | ØªÙ… Ø­ÙØ¸ Ø§Ù„Ø¯ÙˆØ§Ø¡ ÙÙŠ Ø§Ù„Ø¯Ù„ÙŠÙ„. |

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | OK **0 errors, 0 warnings** |
| Localization scan | 866 seed keys, 0 duplicates, 0 keys used but missing |
| SQL of the new queue query on `ClinicDB` | Returned `Partial` inside a rolled-back transaction |
| The three profile `ORDER BY` queries | Compiled on `ClinicDB` |
| UI harness (EN + AR, 36 checks) | 0 failures - first column `PatientNumber` (File No. / Ø±Ù‚Ù… Ø§Ù„Ù…Ù„Ù), phone `01a2b345678901234` -> `01234567890` with `MaxLength = 11`, queue header Payment Status / Ø­Ø§Ù„Ø© Ø§Ù„Ø¯ÙØ¹, labels Paid / No invoice, Save Medicine button present, hidden until needed and localized, dialog prefilled |
| Database chain of `MedicineBLL.SaveAsync` | 4/4 - insert, duplicate-name refusal, `MedicineCreated` audit row, delete and cleanup |

The harness is a temporary project outside the solution (`%TEMP%\opencode\changecheck`); it
references the built assembly and is not part of the delivered application.

### Assumptions made in Phase 11

1. **There is no `Patients.PatientNumber` column** in the fixed schema, so `PatientID` is the
   file number and is exposed as `Patient.PatientNumber`. If a real file-number column is added
   later, only that property and the grid binding need to change.
2. **The 11-digit limit is a UI guard, not a new rule**: `PatientBLL.MaxPhoneDigits` is the
   single source of the number, the existing validation and its localized message are kept
   unchanged, and mobil lines that start with `0` are unaffected.
3. **The profile lists were already newest first**; only deterministic tie-breakers were added
   so rows created in the same second keep a stable order.
4. **Queue payment status comes from the latest non-cancelled invoice** of the appointment
   (`OUTER APPLY ... ORDER BY InvoiceID DESC`), so a cancelled invoice no longer colours the
   row. "No invoice" keeps the normal row colour with muted text, while Paid / Partial /
   Unpaid reuse `InvoiceVisuals` (green / yellow / red).
5. **The queue reloads after every invoice action**, including printing, because creating or
   paying an invoice changes the column.
6. **"Save Medicine" is gated by `MedicinesManage`** (Doctor only through
   `PermissionService`), uses the existing duplicate-name rule and writes the existing
   `MedicineCreated` audit entry. The button only appears when the typed name has no exact
   dictionary match, so a receptionist never sees it and the doubled entry cannot be created.
7. **The dialog does not touch the prescription**: it saves to `EgyptianMedicines` and puts the
   saved medicine back into the lookup of `PrescriptionItemForm`, so the doctor keeps the
   dosage and instructions already entered.


## Phase 12 - Password recovery with a Recovery Key (COMPLETED)

This phase adds self-service password recovery for Doctor / SuperAdmin accounts without
changing any existing class, method or database object name. All SQL stays in `UserDAL`, is
parameterized, and the recovery rules live in `RecoveryKeyBLL` (the UI only collects and
displays values). The plaintext recovery key exists only in memory: the database stores a
PBKDF2 hash plus a random salt, and the key is shown once so the user can write it down.

### Files created

| File | Contents |
|---|---|
| `Database/03_AddUserRecoveryKey.sql` | Idempotent `ALTER TABLE dbo.Users` migration: adds `RecoveryKeyHash NVARCHAR(200) NULL`, `RecoveryKeySalt NVARCHAR(200) NULL`, `RecoveryFailedAttempts INT NOT NULL DEFAULT 0`, `RecoveryLockoutUntil DATETIME2(0) NULL`, the `CK_Users_RecoveryFailedAttempts` check constraint, a backfill of the counter and verification output. |
| `BLL/RecoveryKeyBLL.cs` | `RecoveryKeyIssue` DTO plus `RecoveryKeyBLL`: key generation / formatting / normalization, issuing at creation and first login, regeneration from Settings, password recovery, lockout and auditing. |
| `UI/RecoveryKeyForm.cs` | One-time key dialog: grouped read-only key, Copy, Print, warning and a mandatory "I saved the recovery key in a safe place" check box before Close is enabled. |
| `UI/ForgotPasswordForm.cs` | Login-screen recovery dialog: username + recovery key + new password + confirmation; calls `RecoveryKeyBLL.RecoverPasswordAsync` and shows the new key once. |
| `UI/CurrentPasswordPromptForm.cs` | Small confirmation dialog used before regenerating the recovery key from Settings; it only collects the current password and never verifies it itself. |

### Files modified

| File | Change |
|---|---|
| `Models/User.cs` | Added `RecoveryKeyHash`, `RecoveryKeySalt`, `RecoveryFailedAttempts`, `RecoveryLockoutUntil`, the in-memory-only `IssuedRecoveryKey`, and the calculated `HasRecoveryKey`, `IsRecoveryLockedOut`, `RecoveryLockoutMinutesRemaining`. |
| `DAL/UserDAL.cs` | `SelectColumns` and the placeholder-SuperAdmin query now read the four recovery columns; `Map` reads them with DBNull guards. Added `UpdateRecoveryKeyAsync`, `UpdateRecoveryStateAsync`, `ResetRecoveryStateAsync` and the single-statement `UpdatePasswordAndRecoveryKeyAsync`. |
| `BLL/UserBLL.cs` | `CreateAsync` issues a recovery key for a new Doctor / SuperAdmin before returning, so `UserEditForm` can show it once. |
| `BLL/AuthBLL.cs` | After a successful login, `RecoveryKeyBLL.EnsureKeyOnLoginAsync` gives a legacy Doctor / SuperAdmin without a key a new one (shown once by the login form). |
| `BLL/AuditBLL.cs` | Four action constants: `RecoveryKeyGenerated`, `RecoveryAttemptFailed`, `RecoveryAttemptLocked`, `RecoverySucceeded`. |
| `UI/LoginForm.cs` | Added the "Forgot password?" link, opens `ForgotPasswordForm` with the typed username, and shows a key issued during login through `RecoveryKeyForm`. |
| `UI/SettingsControl.cs` | New "Account recovery" card for Doctor / SuperAdmin with the "Generate new recovery key" button; it asks for the current password, calls `RecoveryKeyBLL.RegenerateForCurrentUserAsync`, then shows the new key once. The card is hidden for a Receptionist. |
| `UI/UserEditForm.cs` | After creating a Doctor / SuperAdmin, displays `user.IssuedRecoveryKey` once in `RecoveryKeyForm` and clears it from memory. |
| `Helpers/Localization.cs` | 36 bilingual keys: `login.forgotPassword`, 31 `recovery.*` keys and 4 `audit.action.Recovery*` keys (table below). |

### Public API created

```csharp
// BLL/RecoveryKeyBLL.cs
public sealed class RecoveryKeyIssue
{
    public string Username { get; init; }
    public string RecoveryKey { get; init; }
    public string DisplayKey { get; }          // XXXX-XXXX-XXXX-XXXX-XXXX-XXXX
}

public static class RecoveryKeyBLL
{
    public const int KeyCharacters = 24;
    public const int GroupLength = 4;
    public const int KeyGroups = 6;
    public const int MaxFailedAttempts = 5;
    public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";
    public const char Separator = '-';
    public const int DisplayLength = 29;
    public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

    public static string GenerateKey();
    public static string FormatKey(string? key);
    public static string NormalizeKey(string? key);
    public static bool IsWellFormed(string? key);
    public static bool CanUseRecoveryKey(string? role);
    public static Task EnsureKeyOnLoginAsync(User? user);
    public static Task<ServiceResult<RecoveryKeyIssue>> RegenerateForCurrentUserAsync(string? currentPassword);
    public static Task<ServiceResult<RecoveryKeyIssue>> RecoverPasswordAsync(
        string? username, string? recoveryKey, string? newPassword, string? confirmPassword);
}

// Models/User.cs
public string? RecoveryKeyHash { get; set; }
public string? RecoveryKeySalt { get; set; }
public int RecoveryFailedAttempts { get; set; }
public DateTime? RecoveryLockoutUntil { get; set; }
public string? IssuedRecoveryKey { get; set; }
public bool HasRecoveryKey { get; }
public bool IsRecoveryLockedOut { get; }
public int RecoveryLockoutMinutesRemaining { get; }

// DAL/UserDAL.cs
public static Task<int> UpdateRecoveryKeyAsync(int userId, string recoveryKeyHash, string recoveryKeySalt);
public static Task<int> UpdateRecoveryStateAsync(int userId, int failedAttempts, DateTime? lockoutUntil);
public static Task<int> ResetRecoveryStateAsync(int userId);
public static Task<int> UpdatePasswordAndRecoveryKeyAsync(
    int userId, string passwordHash, string passwordSalt,
    string recoveryKeyHash, string recoveryKeySalt);

// UI
public RecoveryKeyForm(string? username, string? recoveryKey);
public ForgotPasswordForm(string? presetUsername = null);
public CurrentPasswordPromptForm();
public string CurrentPasswordPromptForm.Password { get; }

// BLL/AuditBLL.cs
public const string ActionRecoveryKeyGenerated = "RecoveryKeyGenerated";
public const string ActionRecoveryAttemptFailed = "RecoveryAttemptFailed";
public const string ActionRecoveryAttemptLocked = "RecoveryAttemptLocked";
public const string ActionRecoverySucceeded = "RecoverySucceeded";
```

Internal helpers added in `RecoveryKeyBLL`: `IssueCoreAsync(User, string)` and
`IssueForNewUserAsync(User)`; they are only called from `UserBLL` / `RecoveryKeyBLL`.

### Behaviour implemented

1. **Database migration** - `Database/03_AddUserRecoveryKey.sql` adds the four columns
   (two nullable NVARCHAR hashes / salts, a non-negative counter and a nullable lockout
   date), backfills existing rows and prints the resulting columns. It is idempotent and
   changes no existing column, index or constraint.
2. **Key issuing** - a new Doctor / SuperAdmin gets a 24-character key made of an
   unambiguous alphabet (no `0/O/1/I/L`) in six groups of four. Only
   `PasswordHasher.CreateHash` output (PBKDF2-SHA256, 150 000 iterations, 32-byte random
   salt) and the salt are stored. Existing Doctor / SuperAdmin accounts without a key
   receive one on their next successful login.
3. **One-time display** - `RecoveryKeyForm` shows the key read-only, with Copy to
   clipboard and a printable key slip. The warning says it cannot be recovered later, and
   the Close button stays disabled until the "I saved it" box is ticked.
4. **Login-screen recovery** - the "Forgot password? / Ù†Ø³ÙŠØª ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ±ØŸ" link opens
   `ForgotPasswordForm`, which validates username, key, new password (minimum 8
   characters) and confirmation. On success it stores the new password, clears both the
   login and recovery counters, immediately invalidates the used key, issues a new key and
   shows it once. The user is not signed in automatically.
5. **Role rule** - only Doctor and SuperAdmin can use or own a recovery key. A
   Receptionist receives the localized message telling him to ask the doctor to reset the
   password from the Users screen; the BLL enforces this even if the form is reached.
6. **Generic errors + lockout** - an unknown username and a wrong key return the same
   `recovery.invalid` message. Five wrong keys lock recovery for 15 minutes
   (`recovery.locked` with the remaining minutes); the login lockout is independent, the
   password is unchanged while recovery is locked and the attempt counter starts fresh
   after the lockout expires.
7. **Audit** - key generation, failed attempts, lockouts and successful recoveries are
   written to `dbo.AuditLog` with the existing audit helper. Details never contain the
   plaintext key (verified by the functional harness).
8. **Settings** - the Doctor / SuperAdmin sees an "Account recovery" card. "Generate new
   recovery key" asks for the current password, verifies it against the stored hash,
   writes a new hash + salt and shows the new key once; the previous key stops working
   immediately. The current password is not cached anywhere.
9. **Localization / RTL** - all new texts come from `L.T(...)`; both the one-time dialog
   and the recovery form follow a runtime language switch and apply
   `RightToLeft` / `RightToLeftLayout`.
10. **Security** - the plaintext key is never written to the database, a log file or the
    audit details. The same PBKDF2 policy as the passwords is used, and no new NuGet
    package was introduced (Clipboard and `PrintDocument` are built into WinForms).

### Localization keys added (36 keys, 895 seed pairs in total)

| Key | English | Arabic |
|---|---|---|
| `login.forgotPassword` | Forgot password? | Ù†Ø³ÙŠØª ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ±ØŸ |
| `recovery.title` | Password Recovery | Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± |
| `recovery.subtitle` | Enter your username, your recovery key and a new password. | Ø£Ø¯Ø®Ù„ Ø§Ø³Ù… Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… ÙˆÙ…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙˆÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø¬Ø¯ÙŠØ¯Ø©. |
| `recovery.keyLabel` | Recovery key | Ù…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© |
| `recovery.keyPlaceholder` | XXXX-XXXX-XXXX-XXXX-XXXX-XXXX | XXXX-XXXX-XXXX-XXXX-XXXX-XXXX |
| `recovery.keyHint` | Type the key exactly as you wrote it down; dashes and spaces are ignored. | Ø§ÙƒØªØ¨ Ø§Ù„Ù…ÙØªØ§Ø­ ÙƒÙ…Ø§ ÙƒØªØ¨ØªÙ‡ ØªÙ…Ø§Ù…Ø§Ù‹Ø› ÙŠØªÙ… ØªØ¬Ø§Ù‡Ù„ Ø§Ù„Ø´Ø±Ø·Ø§Øª ÙˆØ§Ù„Ù…Ø³Ø§ÙØ§Øª. |
| `recovery.submit` | Reset Password | Ø¥Ø¹Ø§Ø¯Ø© ØªØ¹ÙŠÙŠÙ† ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± |
| `recovery.required` | Please enter the username, the recovery key and the new password twice. | ÙŠØ±Ø¬Ù‰ Ø¥Ø¯Ø®Ø§Ù„ Ø§Ø³Ù… Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… ÙˆÙ…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙˆÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø¬Ø¯ÙŠØ¯Ø© Ù…Ø±ØªÙŠÙ†. |
| `recovery.invalid` | The username or the recovery key is incorrect. | Ø§Ø³Ù… Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù… Ø£Ùˆ Ù…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© ØºÙŠØ± ØµØ­ÙŠØ­. |
| `recovery.locked` | Too many wrong recovery attempts. Try again in {0} minute(s). | Ù…Ø­Ø§ÙˆÙ„Ø§Øª Ø§Ø³ØªØ¹Ø§Ø¯Ø© Ø®Ø§Ø·Ø¦Ø© ÙƒØ«ÙŠØ±Ø©. Ø­Ø§ÙˆÙ„ Ù…Ø±Ø© Ø£Ø®Ø±Ù‰ Ø¨Ø¹Ø¯ {0} Ø¯Ù‚ÙŠÙ‚Ø©. |
| `recovery.receptionist` | A receptionist account cannot use password recovery. Ask the doctor to reset the password from the Users screen. | Ù„Ø§ ÙŠÙ…ÙƒÙ† Ù„Ø­Ø³Ø§Ø¨ Ù…ÙˆØ¸Ù Ø§Ù„Ø§Ø³ØªÙ‚Ø¨Ø§Ù„ Ø§Ø³ØªØ®Ø¯Ø§Ù… Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ±. Ø§Ø·Ù„Ø¨ Ù…Ù† Ø§Ù„Ø·Ø¨ÙŠØ¨ Ø¥Ø¹Ø§Ø¯Ø© ØªØ¹ÙŠÙŠÙ† ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ù…Ù† Ø´Ø§Ø´Ø© Ø§Ù„Ù…Ø³ØªØ®Ø¯Ù…ÙŠÙ†. |
| `recovery.success` | The password was changed. Sign in with your new password. | ØªÙ… ØªØºÙŠÙŠØ± ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ±. Ø³Ø¬Ù‘Ù„ Ø§Ù„Ø¯Ø®ÙˆÙ„ Ø¨ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø¬Ø¯ÙŠØ¯Ø©. |
| `recovery.notAllowed` | Password recovery is only available for doctor and administrator accounts. | Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ù…ØªØ§Ø­Ø© Ù„Ø­Ø³Ø§Ø¨Ø§Øª Ø§Ù„Ø£Ø·Ø¨Ø§Ø¡ ÙˆÙ…Ø¯ÙŠØ± Ø§Ù„Ù†Ø¸Ø§Ù… ÙÙ‚Ø·. |
| `recovery.wrongPassword` | The current password is incorrect. | ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø­Ø§Ù„ÙŠØ© ØºÙŠØ± ØµØ­ÙŠØ­Ø©. |
| `recovery.currentPassword` | Current password | ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø­Ø§Ù„ÙŠØ© |
| `recovery.currentPasswordRequired` | Enter your current password first. | Ø£Ø¯Ø®Ù„ ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø­Ø§Ù„ÙŠØ© Ø£ÙˆÙ„Ø§Ù‹. |
| `recovery.currentPasswordHint` | For your security, confirm your current password before a new recovery key is generated. | Ù„Ø£Ù…Ø§Ù† Ø­Ø³Ø§Ø¨ÙƒØŒ Ø£ÙƒÙ‘Ø¯ ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø§Ù„Ø­Ø§Ù„ÙŠØ© Ù‚Ø¨Ù„ Ø¥Ù†Ø´Ø§Ø¡ Ù…ÙØªØ§Ø­ Ø§Ø³ØªØ¹Ø§Ø¯Ø© Ø¬Ø¯ÙŠØ¯. |
| `recovery.requestTitle` | Confirm Your Password | ØªØ£ÙƒÙŠØ¯ ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± |
| `recovery.section` | Account recovery | Ø§Ø³ØªØ¹Ø§Ø¯Ø© Ø§Ù„Ø­Ø³Ø§Ø¨ |
| `recovery.settingsHint` | The recovery key lets you reset your password from the login screen if you forget it. It is shown only once. | Ù…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙŠØªÙŠØ­ Ù„Ùƒ Ø¥Ø¹Ø§Ø¯Ø© ØªØ¹ÙŠÙŠÙ† ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ù…Ù† Ø´Ø§Ø´Ø© Ø§Ù„Ø¯Ø®ÙˆÙ„ Ø¥Ø°Ø§ Ù†Ø³ÙŠØªÙ‡Ø§. ÙŠÙØ¹Ø±Ø¶ Ù…Ø±Ø© ÙˆØ§Ø­Ø¯Ø© ÙÙ‚Ø·. |
| `recovery.generateNew` | Generate new recovery key | Ø¥Ù†Ø´Ø§Ø¡ Ù…ÙØªØ§Ø­ Ø§Ø³ØªØ¹Ø§Ø¯Ø© Ø¬Ø¯ÙŠØ¯ |
| `recovery.generated` | A new recovery key was generated. The previous key no longer works. | ØªÙ… Ø¥Ù†Ø´Ø§Ø¡ Ù…ÙØªØ§Ø­ Ø§Ø³ØªØ¹Ø§Ø¯Ø© Ø¬Ø¯ÙŠØ¯. Ø§Ù„Ù…ÙØªØ§Ø­ Ø§Ù„Ø³Ø§Ø¨Ù‚ Ù„Ù… ÙŠØ¹Ø¯ ØµØ§Ù„Ø­Ø§Ù‹. |
| `recovery.onceWarning` | This key is shown ONLY ONCE. Write it down now and keep it in a safe place; it cannot be recovered later. | ÙŠÙØ¹Ø±Ø¶ Ù‡Ø°Ø§ Ø§Ù„Ù…ÙØªØ§Ø­ Ù…Ø±Ø© ÙˆØ§Ø­Ø¯Ø© ÙÙ‚Ø·. Ø§ÙƒØªØ¨Ù‡ Ø§Ù„Ø¢Ù† ÙˆØ§Ø­ØªÙØ¸ Ø¨Ù‡ ÙÙŠ Ù…ÙƒØ§Ù† Ø¢Ù…Ù†Ø› Ù„Ø§ ÙŠÙ…ÙƒÙ† Ø§Ø³ØªØ¹Ø§Ø¯ØªÙ‡ Ù„Ø§Ø­Ù‚Ø§Ù‹. |
| `recovery.keyFor` | Recovery key of: {0} | Ù…ÙØªØ§Ø­ Ø§Ø³ØªØ¹Ø§Ø¯Ø© Ø§Ù„Ø­Ø³Ø§Ø¨: {0} |
| `recovery.copy` | Copy | Ù†Ø³Ø® |
| `recovery.copied` | The key was copied to the clipboard. | ØªÙ… Ù†Ø³Ø® Ø§Ù„Ù…ÙØªØ§Ø­ Ø¥Ù„Ù‰ Ø§Ù„Ø­Ø§ÙØ¸Ø©. |
| `recovery.print` | Print | Ø·Ø¨Ø§Ø¹Ø© |
| `recovery.printTitle` | Recovery Key | Ù…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© |
| `recovery.printHint` | Keep this paper in a safe place. Anybody who knows this key can change the password. | Ø§Ø­ØªÙØ¸ Ø¨Ù‡Ø°Ù‡ Ø§Ù„ÙˆØ±Ù‚Ø© ÙÙŠ Ù…ÙƒØ§Ù† Ø¢Ù…Ù†. Ù…Ù† ÙŠØ¹Ø±Ù Ù‡Ø°Ø§ Ø§Ù„Ù…ÙØªØ§Ø­ ÙŠÙ…ÙƒÙ†Ù‡ ØªØºÙŠÙŠØ± ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ±. |
| `recovery.printedOn` | Printed on {0} | ØªÙ…Øª Ø§Ù„Ø·Ø¨Ø§Ø¹Ø© ÙÙŠ {0} |
| `recovery.iSaved` | I saved the recovery key in a safe place | Ù„Ù‚Ø¯ Ø­ÙØ¸Øª Ù…ÙØªØ§Ø­ Ø§Ù„Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙÙŠ Ù…ÙƒØ§Ù† Ø¢Ù…Ù† |
| `recovery.savedRequired` | Please confirm that you saved the key before closing this window. | ÙŠØ±Ø¬Ù‰ ØªØ£ÙƒÙŠØ¯ Ø­ÙØ¸ Ø§Ù„Ù…ÙØªØ§Ø­ Ù‚Ø¨Ù„ Ø¥ØºÙ„Ø§Ù‚ Ù‡Ø°Ù‡ Ø§Ù„Ù†Ø§ÙØ°Ø©. |
| `audit.action.RecoveryKeyGenerated` | Recovery key generated | Ø¥Ù†Ø´Ø§Ø¡ Ù…ÙØªØ§Ø­ Ø§Ø³ØªØ¹Ø§Ø¯Ø© |
| `audit.action.RecoveryAttemptFailed` | Failed password recovery | Ù…Ø­Ø§ÙˆÙ„Ø© Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙƒÙ„Ù…Ø© Ù…Ø±ÙˆØ± ÙØ§Ø´Ù„Ø© |
| `audit.action.RecoveryAttemptLocked` | Password recovery locked | Ù‚ÙÙ„ Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± |
| `audit.action.RecoverySucceeded` | Password recovered | Ø§Ø³ØªØ¹Ø§Ø¯Ø© ÙƒÙ„Ù…Ø© Ø§Ù„Ù…Ø±ÙˆØ± Ø¨Ù†Ø¬Ø§Ø­ |

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (Debug, net8.0-windows) | OK **0 errors, 0 warnings** |
| `Database/03_AddUserRecoveryKey.sql` on `ClinicDB` | Applied; `sys.columns` shows `RecoveryKeyHash` / `RecoveryKeySalt` `nvarchar` nullable, `RecoveryFailedAttempts` `int` NOT NULL, `RecoveryLockoutUntil` `datetime2` nullable |
| Functional harness `recoverycheck` against the real `ClinicDB` | **49/49 checks passed** - key alphabet / formatting / normalization, key issuing on creation, hash-only storage, generic errors, 5-attempt / 15-minute lockout, correct key refused while locked, password recovery, old password rejected, new password accepted, old key invalidated, validation, receptionist refusal, inactive account, Settings regeneration, first-login issuing for legacy accounts, all four audit actions and no plaintext key in the audit log; the temporary test user and its audit rows were removed |
| UI harness `uicheck` (English + Arabic, 18 checks) | **18/18 passed** - Forgot-password link and Arabic label, RTL on the login form, grouped read-only key, Close disabled until "I saved it", localized Copy / Print / Close, Arabic warning, username prefill, recovery dialog labels, current-password prompt, Doctor sees the recovery card, Receptionist does not; no missing-localization warnings |
| Localization scan | 895 seed keys, 0 duplicate keys, 0 literal `L.T("...")` keys used but missing (the only unmatched literal was the documentation comment `L.T("key")`) |

The two harnesses are temporary projects outside the solution (`%TEMP%\opencode\recoverycheck`
and `%TEMP%\opencode\uicheck`); they reference the built assembly and are not part of the
delivered application. On this machine they were started with
`DOTNET_ROLL_FORWARD=Major` because only the .NET 10 shared runtime is installed while the
application still targets `net8.0-windows`.

### Assumptions made in Phase 12

1. **Recovery keys are a Doctor / SuperAdmin feature only**, exactly as requested. A
   Receptionist has all four recovery columns NULL / 0 and is told to ask the doctor to
   reset his password from the Users screen; the rule is enforced in `RecoveryKeyBLL`, not
   only by hiding the Settings card.
2. **The key alphabet omits `0`, `O`, `1`, `I` and `L`** so a handwritten key can be typed
   back without confusion. `NormalizeKey` ignores case, dashes, spaces and other
   non-alphanumeric characters, so both `XXXX-XXXX-XXXX-XXXX-XXXX-XXXX` and the canonical
   24-character form are accepted.
3. **The existing `PasswordHasher` policy is reused** (PBKDF2-SHA256, 150 000 iterations,
   random 32-byte salt) for both the password and the recovery key. No second hashing
   scheme was introduced.
4. **Recovery lockout is independent of login lockout.** Five wrong keys lock password
   recovery for 15 minutes but do not lock the account; after the lockout expires the
   counter starts again from zero. A successful recovery clears both the login and the
   recovery counters.
5. **The used key is single-use:** a successful recovery immediately replaces it with a
   newly generated key, which is shown once. The caller is not signed in automatically and
   must use the new password on the login screen.
6. **Unknown username and wrong key intentionally share one message** (`recovery.invalid`)
   so the form cannot be used to discover valid usernames. The audit log still records the
   distinction internally.
7. **The plaintext key is never persisted.** It exists only in the `User.IssuedRecoveryKey`
   property / `RecoveryKeyIssue` returned to the UI, is cleared after the one-time dialog
   and is never written to a log, the audit log or the database.
8. **Settings regeneration requires the current password** as a defence against an
   unattended session; the password is verified against the stored hash in the BLL and is
   never cached. The button is also gated by `Permission.SettingsManage` and the card is
   hidden for a Receptionist.
9. **`Database/03_AddUserRecoveryKey.sql` is a migration script**, like
   `02_AddUserThemeKey.sql`: it must be run once on an existing database before starting
   the new build. The base `01_CreateDatabase.sql` was left untouched so the phase delivers
   the requested idempotent `ALTER` script and no previously delivered script changes
   meaning.
10. **No new NuGet package** was added: Copy uses `Clipboard`, Print uses
    `System.Drawing.Printing.PrintDocument`, and all database work continues through raw
    `Microsoft.Data.SqlClient` in `UserDAL`.
11. **The one-time dialog cannot be dismissed with the check box unticked**, including via
    the window close button; this follows the request to require "I saved it" before
    closing. Alt+F4 / the X button show the localized `recovery.savedRequired` message.
12. **No existing class, method, column or localization key was renamed.** The only new
    database objects are the four `Users` columns and one check constraint created by the
    migration script.

---

## Phase 13 â€” Invoice cancellation rules, cancelled-invoice report and personal settings (COMPLETED)

This phase was resumed from an interrupted session. Before writing any code the completed
parts were checked against `PROGRESS.md`, the actual source files and the live `ClinicDB`
schema; finished work was kept and only the remaining verification / documentation was done.

### Requested changes

1. A Receptionist may cancel an invoice only when it was created **today** in his own clinic,
   after entering a mandatory reason (at least 5 characters) and confirming the cancellation.
   Doctor / SuperAdmin have no date limit.
2. The cancellation is written to the audit log (user, invoice, amount, reason).
   A cancelled invoice is **kept forever**, can never be paid or edited afterwards and is
   never physically deleted.
3. The Doctor's Financial Reports screen gets a **Cancelled invoices** table (date, invoice
   number, patient, amount, reason, who cancelled), filtered by the report date range and
   excluded from revenue.
4. The Receptionist can open the Settings screen but sees only **Theme, Language and Time
   format**. Clinic information, working days / hours, printing, backup / restore, the
   recovery key and the audit log are hidden and blocked in the BLL.
5. The **12h / 24h** clock is a per-user preference (default 12h; Arabic `Øµ` / `Ù…`). It is
   applied centrally, so every open screen, date/time picker, invoice, prescription, report,
   audit entry and printout follows immediately, in both languages.
6. Arabic + English localization keys for every new text; existing members are not renamed.

### Files created

| File | Contents |
|---|---|
| `Database/04_AddInvoiceCancelAndUserTimeFormat.sql` | Idempotent migration: `Users.TimeFormat NVARCHAR(5) NOT NULL DEFAULT '12h'` + `CK_Users_TimeFormat`, `Invoices.CancelledBy INT NULL` (FK to `Users`), `Invoices.CancelledDate DATETIME2(0) NULL`; backfills `CancelledDate` for legacy cancelled rows and leaves every other table / script untouched. |

### Files modified

| File | Change |
|---|---|
| `Models/User.cs` | New `UserTimeFormats` constants / helpers and `User.TimeFormat` (default `12h`). |
| `Models/Invoice.cs` | `CancelledBy`, `CancelledByName` (join-only) and `CancelledDate`. |
| `Models/FinancialReport.cs` | New `ReportCancelledInvoiceRow` and `FinancialReport.CancelledInvoices`. |
| `DAL/UserDAL.cs` | Select / insert / map `TimeFormat`; new `UpdateTimeFormatAsync`. |
| `DAL/InvoiceDAL.cs` | Selects and maps the cancellation fields (with `LEFT JOIN dbo.Users cu`); `CancelAsync` stores status, reason, user and moment and refuses a row that is already cancelled. |
| `DAL/ReportDAL.cs` | Cancelled-invoice query (own row set, `QueueDate` range, `LEFT JOIN` the cancelling user); revenue / charged / outstanding queries exclude cancelled invoices. |
| `BLL/InvoiceBLL.cs` | Mandatory reason, minimum length, today-only rule, cancelling user, audit entry, re-check of clinic / status / date. |
| `BLL/SettingsBLL.cs` | `SaveLanguageAsync` and `SaveTimeFormatAsync` (personal preference, no `SettingsManage` needed); clinic / application saves still require `SettingsManage`. |
| `BLL/AuthBLL.cs` | Applies `Localization.SetTimeFormat(user.TimeFormat)` right after a successful sign-in. |
| `BLL/AuditBLL.cs` | New `ActionTimeFormatChanged` constant and its `audit.action.*` label. |
| `Helpers/PermissionService.cs` | New `BillingCancelAnyDate` and `SettingsPersonalView` permissions; `AppModule.Settings` now maps to the personal view; Doctor / SuperAdmin / Receptionist grants updated. |
| `Helpers/Localization.cs` | Time-format state + `TimeFormatChanged` event; `TimePattern`, `DateTimePattern`, `FormatTime(DateTime / TimeSpan)`, date-picker helpers and all new Arabic / English keys. |
| `Helpers/ReportExcelExporter.cs` | Fifth worksheet **Cancelled invoices** (date, number, patient, amount, reason, cancelled by) and the "excluded from revenue" note. |
| `UI/BaseUserControl.cs` | Subscribes to `TimeFormatChanged`, re-localizes / refreshes and unsubscribes on dispose. |
| `UI/CancelInvoiceForm.cs` | Minimum reason length, localized confirmation with number / patient / amount / reason, today-only hint. |
| `UI/BillingControl.cs` | Cancel button respects the date rule; the click handler shows the localized explanation and re-checks before opening the dialog. |
| `UI/SettingsControl.cs` | App icon restructured: personal card (theme + language + 12h/24h) for every role, clinic / printing / recovery / backup cards hidden and disabled without the matching permission; saves personal preferences through the BLL. |
| `UI/ReportsControl.cs` | Fourth tab **Cancelled invoices** with its grid, columns, tooltips and localized headers. |
| `UI/ReportPrinter.cs` | Paginated cancelled-invoice pages after the day table plus a cancelled count / amount line in the summary. |
| `UI/AppointmentForm.cs` | Appointment slots are rendered with `Localization.FormatTime` (12h / 24h). |
| `UI/AppointmentsControl.cs`, `UI/AuditLogControl.cs`, `UI/BillingControl.cs`, `UI/ExpenseForm.cs`, `UI/ExpensesControl.cs`, `UI/ReportsControl.cs` | Date pickers use the central `Localization.DatePattern` instead of a hard-coded pattern. |

### Database changes applied

`Database/04_AddInvoiceCancelAndUserTimeFormat.sql` was executed against `ClinicDB`; the live
schema now contains:

| Object | Verified state |
|---|---|
| `dbo.Users.TimeFormat` | `nvarchar(5) NOT NULL`, default `(N'12h')`; existing 4 users are `12h`. |
| `CK_Users_TimeFormat` | `TimeFormat = N'12h' OR TimeFormat = N'24h'`. |
| `dbo.Invoices.CancelledBy` | `int NULL`, FK `FK_Invoices_CancelledBy_Users` to `dbo.Users(UserID)`. |
| `dbo.Invoices.CancelledDate` | `datetime2 NULL`. |

### Public API added / changed

```csharp
// Models
UserTimeFormats.TwelveHour / TwentyFourHour / All
UserTimeFormats.IsKnown(string? format)
UserTimeFormats.Normalize(string? format)
UserTimeFormats.ToDisplayKey(string? format)
User.TimeFormat
Invoice.CancelledBy / CancelledByName / CancelledDate
ReportCancelledInvoiceRow { InvoiceID, DailyQueueNumber, QueueDate, PatientName, TotalAmount,
                            AmountPaid, CancelReason, CancelledDate, CancelledByName }
FinancialReport.CancelledInvoices

// DAL
Task<int> UserDAL.UpdateTimeFormatAsync(int userId, string? timeFormat)
Task<int> InvoiceDAL.CancelAsync(int clinicId, int invoiceId, string cancelReason,
                                 int? cancelledBy = null)

// BLL
const int InvoiceBLL.MinCancelReasonLength = 5
bool InvoiceBLL.IsCancellationDateAllowed(DateTime invoiceDate)
Task<ServiceResult> InvoiceBLL.CancelAsync(int invoiceId, string? reason)
Task<ServiceResult> SettingsBLL.SaveLanguageAsync(string? language)
Task<ServiceResult> SettingsBLL.SaveTimeFormatAsync(string? timeFormat)
const string AuditBLL.ActionTimeFormatChanged = "TimeFormatChanged"

// Localization
event EventHandler? Localization.TimeFormatChanged
Localization.CurrentTimeFormat / Uses24HourTime / TimePattern / DateTimePattern
Localization.SetTimeFormat(string? timeFormat)
Localization.NormalizeTimeFormat(string? timeFormat)
Localization.FormatTime(DateTime value) / FormatTime(TimeSpan value)
Localization.ApplyDatePickerFormat(DateTimePicker? picker)
Localization.ApplyDateTimePickerFormat(DateTimePicker? picker)

// Permissions
Permission.BillingCancelAnyDate
Permission.SettingsPersonalView
```

### Behaviour implemented

* **Cancellation rules** â€” `InvoiceBLL.CancelAsync` requires `BillingCancel`, a clinic, a
  non-blank reason of 5â€“500 characters, a non-cancelled invoice and (for a Receptionist only)
  `InvoiceDate` = today. A Doctor / SuperAdmin passes the date rule through
  `BillingCancelAnyDate`. The DAL update is parameterized and filters by `ClinicID`; the
  invoice keeps its amounts and only its status / reason / cancelling user / moment change.
* **Confirmation and audit** â€” `CancelInvoiceForm` shows the invoice number, patient, amount
  and reason in a localized Yes / No warning (default button = No), then the BLL writes an
  `AuditLog` row with the actor, invoice, queue number, amount, paid amount and reason.
  The cancellation is audited as `InvoiceCancelled`; a second attempt fails with
  `billing.alreadyCancelled`.
* **No payment after cancellation** â€” `CanCollect` returns false for `Cancelled`, and
  `CollectPaymentAsync` returns `billing.cannotPayCancelled`. There is no delete path for an
  invoice anywhere in the DAL.
* **Reports** â€” the report row set `FinancialReport.CancelledInvoices` lists every cancelled
  invoice in the selected `QueueDate` range, newest cancellation first, with the cancelling
  user's full name. The UI has a fourth tab, Excel has a fifth worksheet and printing has
  dedicated paginated pages. Cancelled invoices are excluded from revenue, charged, collected
  and outstanding totals; their count and amount are printed / exported as a separate summary.
* **Receptionist Settings** â€” the Settings module is reachable for every role
  (`SettingsPersonalView`). The clinic, printing, recovery and backup cards are hidden without
  `SettingsManage` / `BackupRestore`, and `SettingsBLL.SaveClinicAsync` /
  `SaveApplicationAsync` / backup / audit-log BLL methods re-check their permission, so a
  hand-crafted call is refused too. A Receptionist may change the application language and his
  own theme / time format only.
* **Personal clock** â€” the format is loaded on sign-in, saved to `dbo.Users.TimeFormat` and
  applied through `Localization`. `BaseUserControl` refreshes every loaded screen on
  `TimeFormatChanged`; `FormatTime` / `FormatDateTime` are used by appointments, billing,
  prescriptions, reports, audit log and printouts, and the Arabic culture supplies `Øµ` / `Ù…`.
  When the language flips, all labels and the RTL layout are rebuilt from the dictionary.

### Localization keys added / updated

| Key | English |
|---|---|
| `billing.reasonTooShort` | Please enter a cancellation reason of at least {0} characters. |
| `billing.cancelTodayOnly` | A receptionist can cancel only invoices created today. |
| `billing.cancelConfirmDetails` | Cancel invoice #{0} for {1}? Amount / reason / "kept in the records" details. |
| `billing.cancelDialogTitle` | Confirm cancellation |
| `billing.cannotPayCancelled` | A cancelled invoice cannot receive a payment. |
| `billing.cancelHint` | The invoice stays in the records and is marked as cancelled. |
| `reports.cancelledInvoices` | Cancelled invoices |
| `reports.cancelledAt` | Cancellation date |
| `reports.cancelledReason` | Reason |
| `reports.cancelledBy` | Cancelled by |
| `reports.cancelledCount` | Cancelled invoices |
| `reports.cancelledTotal` | Cancelled amount |
| `reports.noCancelledInvoices` | No cancelled invoices in this period. |
| `reports.amount` | Amount |
| `reports.excludedCancelled` | Cancelled invoices are excluded from the revenue. |
| `settings.personalSection` | Personal Preferences |
| `settings.personalHint` | The theme and the time format are saved to your account; the language is applied immediately. |
| `settings.timeFormat` | Time format |
| `settings.timeFormat12` | 12-hour (AM/PM) |
| `settings.timeFormat24` | 24-hour |
| `settings.invalidTimeFormat` | Unknown time format. |
| `settings.timeFormatSaved` | Time format saved. |
| `audit.action.TimeFormatChanged` | Time format changed |

Each key has an Arabic counterpart in the same `Seed` table. Existing keys
(`billing.alreadyCancelled`, `billing.cancelled`, `billing.cancelInvoice`,
`billing.cancelReason`, `billing.cancelConfirm`, `billing.status.cancelled`,
`settings.saved`, `nav.settings`, ...) were reused unchanged. The old
`settings.themeSection` / `settings.languageHint` entries remain in the dictionary but are no
longer referenced by the restructured Settings card.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (Debug, `net8.0-windows`) | **0 errors, 0 warnings** |
| Migration `04_AddInvoiceCancelAndUserTimeFormat.sql` on `ClinicDB` | Applied; `sys.columns` shows `TimeFormat` (`nvarchar(5)`, NOT NULL, default `12h`), `CancelledBy` (`int`, NULL), `CancelledDate` (`datetime2`, NULL); `CK_Users_TimeFormat` and `FK_Invoices_CancelledBy_Users` exist; all 4 existing users remain `12h` |
| Functional harness `%TEMP%\opencode\phase13check` against the real `ClinicDB` | **93/93 checks passed** (0 failures) |
| Localization scan | **916 seed keys, 0 duplicate keys**, every new key present with a non-empty English and Arabic value |
| Temporary data cleanup | The harness removed its clinic, users, patient, invoices, queue counter and audit rows; a follow-up query found 0 remaining `PHASE13_*` rows |

The functional harness covered, in one run:

* receptionist login, `SettingsPersonalView` allowed, `SettingsManage` / `BackupRestore` /
  `AuditLogView` / `ReportsView` / `BillingCancelAnyDate` denied, Settings module visible,
  Backup module hidden;
* cancellation with `null`, blank and 3-character reasons refused with
  `billing.reasonRequired` / `billing.reasonTooShort`;
* an old invoice refused for the receptionist with `billing.cancelTodayOnly` and accepted for
  the Doctor;
* today's invoice cancelled, row kept, status / reason / canceller / moment persisted, amounts
  unchanged, `InvoiceCancelled` audit row with actor, amount and reason;
* second cancellation and payment on the cancelled invoice refused
  (`billing.alreadyCancelled`, `billing.cannotPayCancelled`);
* receptionist backup and financial report refused with `msg.noPermission`;
* 12h â†’ 24h â†’ 12h save, per-user `Users.TimeFormat` update, `TimeFormatChanged` event,
  English and Arabic `FormatTime` / `FormatDateTime`, invalid format refused, audit row
  written;
* Doctor report lists both cancelled invoices with patient, amount, reason, canceller and
  moment, and the cancellation date is the cancellation moment;
* every new localization key present in both dictionaries.

### Assumptions made in Phase 13

1. **"Created today" is checked against `Invoices.InvoiceDate`**, the moment the invoice was
   registered, using the server's local date. `QueueDate` remains the business day used by the
   financial report, so a deliberately back-dated invoice is still limited by its registration
   date.
2. **The default clock is 12h** for every existing and new account; the migration's column
   default backfills existing users without touching their data. `UserTimeFormats.Normalize`
   treats any unknown value as 12h but `SaveTimeFormatAsync` rejects unknown values instead of
   silently storing them.
3. **The language remains application-wide** (as in Phases 1â€“12); only the theme and the time
   format are per user. A Receptionist may change the language because it is an application
   preference, but not any clinic / printer / backup setting.
4. **Doctor / SuperAdmin have no cancellation date limit** through
   `Permission.BillingCancelAnyDate`. The receptionist rule is enforced a second time in
   `InvoiceBLL`, so hiding a button is never the only protection.
5. **Cancelled invoices are soft-deleted only in the business sense**: the row stays with all
   its amounts, keeps its queue number and is excluded from revenue / charged / outstanding
   totals. The report and the summary show its count and amount separately so the doctor can
   see what was cancelled.
6. **The cancelled-invoice report is filtered by `QueueDate`** (the same period as the rest of
   the financial report) and ordered by the cancellation moment; a legacy cancelled row without
   `CancelledDate` falls back to its invoice date in the grid.
7. **The report / Excel / print layouts were extended, not replaced**: the first three tabs and
   sheets keep their order and meaning, and the cancelled table is appended as the fourth tab /
   fifth sheet / extra printed pages.
8. **`Database/01_CreateDatabase.sql` was not edited.** Like Phases 2 and 3, Phase 13 ships an
   idempotent migration (`04_...sql`) that must be run once on an existing database before
   starting the new build. A fresh database runs `01` and then the migrations in order.
9. **No new NuGet package** was added and no web component was introduced; the phase uses the
   existing raw `Microsoft.Data.SqlClient` DAL, `ClosedXML` export and `System.Drawing`
   printing.
10. **The temporary harness is not part of the solution.** It lives in
    `%TEMP%\opencode\phase13check`, references `ClinicManagement.csproj`, and was run with
    `DOTNET_ROLL_FORWARD=LatestMajor` because this machine has only the .NET 10 shared runtime
    while the application targets `net8.0-windows`.
11. **No existing class, method, database column or localization key was renamed.** The only
    schema objects added are the three columns, the `DF_Users_TimeFormat` default constraint,
    `CK_Users_TimeFormat` and `FK_Invoices_CancelledBy_Users` created by the migration.
12. **No SQL was added to the UI**: cancellation, time-format persistence, report loading and
    every permission re-check stay in the BLL / DAL.

---

## Phase 14 - New booking flow (existing/new patient) and manual-only check-in (COMPLETED)

### Files created

| File | Purpose |
|---|---|
| `UI/PatientSearchStepForm.cs` | Step 1 of the booking wizard: "Existing patient" (search by name / phone / file number with an allergy warning) or "New patient" (opens `PatientForm` and returns the saved patient). `SelectedPatient` is non-null only when `DialogResult == OK`. |

### Files modified

| File | Change |
|---|---|
| `UI/AppointmentsControl.cs` | `OnAddClick` now runs `RunBookingWizardAsync`: step 1 patient selection (`PatientSearchStepForm`), step 2 appointment details (`AppointmentForm` with the patient locked), step 3 optional invoice dialog (`InvoiceWorkflow.EnsureInvoiceAsync`). **The former automatic check-in of today's appointments was removed.** |
| `UI/AppointmentForm.cs` | `AppointmentForm(Appointment? appointment, Patient? preselectedPatient = null)`: the booking wizard preselects and locks the patient chosen in step 1. No existing member renamed. |
| `Helpers/Localization.cs` | Added the 10 `booking.*` keys of the wizard. **Removed** `booking.checkedInToday`, `booking.checkInFailed` and `audit.action.BookingCheckIn` (only used by the automatic check-in). |
| `BLL/AuditBLL.cs` | **Removed** the `ActionBookingCheckIn` constant (only used by the automatic check-in). Every other action constant is unchanged. |
| `PROGRESS.md` | This section. |

### Public API added

```csharp
sealed class PatientSearchStepForm : Form     // Patient? SelectedPatient { get; }
AppointmentForm(Appointment? appointment, Patient? preselectedPatient = null)   // overload
```

### Behaviour

* **A new appointment always stays `Booked`**, even when its date is today. There is no
  checkbox and no option: `AppointmentBLL.CreateAsync` sets `Status = Booked` and the UI
  never changes it after the save.
* **Invoice dialog** - after the appointment is saved the wizard opens
  `InvoiceWorkflow.EnsureInvoiceAsync` (only for users with `BillingCreate`). Closing the
  dialog without saving leaves the appointment `Booked` with no invoice; an invoice can be
  created later from the Appointments screen or the Daily Queue. Saving an invoice for a
  `Booked` visit is allowed (`InvoiceBLL` only checks the patient / appointment / amounts)
  and does not change the appointment status.
* **Manual check-in is unchanged**:
  * Appointments screen - the "Check In" button on a `Booked` row calls
    `AppointmentBLL.CheckInAsync` (permission `AppointmentsManage`), writes the
    `AppointmentStatusChanged` audit row and then offers the invoice dialog.
  * Daily Queue - the "Check In" button on a `Booked` row calls the same
    `AppointmentBLL.CheckInAsync` (permission `QueueCheckIn`), audit logged, and offers the
    invoice dialog when the visit has no invoice yet.
* **Daily Queue visibility** - `AppointmentDAL.GetQueueAsync` has no status filter, so
  today's `Booked` appointments are listed next to the checked-in ones and show the status
  text `appointments.status.booked` = **"Booked" / "Ù…Ø­Ø¬ÙˆØ²"**. No change was needed there.
* **Permissions / audit / patient step** are exactly as before: `AppointmentsManage` to
  open the wizard, `BillingCreate` for the invoice dialog, `QueueCheckIn` for the queue
  check-in; `AppointmentCreated` is written by the BLL on save.

### Localization keys

* Added (booking wizard): `booking.stepPatientTitle`, `booking.choosePatientType`,
  `booking.existingPatient`, `booking.newPatient`, `booking.searchHint`,
  `booking.searchPlaceholder`, `booking.continue`, `booking.selectPatientFirst`,
  `booking.appointmentSaved`, `booking.invoiceSkipped`.
* Removed (automatic check-in): `booking.checkedInToday`, `booking.checkInFailed`,
  `audit.action.BookingCheckIn`.
* `Localization` now holds **926** seed keys (Arabic + English), 0 duplicate keys.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (Debug, `net8.0-windows`) | **0 errors, 0 warnings** |
| Functional harness `%TEMP%\opencode\bookingcheck` against the real `ClinicDB` | **18/18 checks passed** (0 failures) |
| Temporary data cleanup | The harness removed its clinic, users, patient, appointments, invoice, queue counter and audit rows |

The harness covered, in one run (signed in as a Receptionist):

* `AppointmentBLL.CreateAsync` for **today** returns a `Booked` appointment; the stored
  `Appointments.Status` is `Booked` (no automatic check-in);
* the appointment appears in `GetDailyQueueAsync(today)` with status `Booked`, displayed as
  "Booked" in English and "Ù…Ø­Ø¬ÙˆØ²" in Arabic;
* an invoice can be saved for that `Booked` visit and the appointment stays `Booked`;
* `AppointmentBLL.CheckInAsync` moves it to `CheckedIn`, the database stores `CheckedIn`,
  the queue shows "Checked In", and exactly one `AppointmentStatusChanged` audit row is
  written for the appointment;
* `booking.checkedInToday`, `booking.checkInFailed` and `audit.action.BookingCheckIn` no
  longer exist, while `booking.appointmentSaved` still resolves.

### Assumptions made in Phase 14

1. **Stage 4 of the booking flow is now the invoice step**; the former step 4 (automatic
   check-in of today's appointments) was deleted completely, not disabled by a flag.
2. **Check-in is always manual** and is performed by the existing `AppointmentBLL.CheckInAsync`
   (same permission, transition and audit rules). No new status value, column or option was
   introduced.
3. **The invoice dialog stays optional and unchanged**: closing it does not roll back the
   appointment, and it never checks the patient in.
4. **`booking.invoiceSkipped` was kept** although the wizard currently shows
   `booking.appointmentSaved` only; it belongs to the booking-flow messages and may be used
   by a later UI tweak. Only keys that existed solely for the automatic check-in were removed.
5. **No database change** was required: `Appointments.Status` already allows `Booked`, and the
   daily queue query already returns every status of the day.
6. **No existing class, method, member or database object was renamed.**
7. The temporary harness is not part of the solution and was run with
   `DOTNET_ROLL_FORWARD=LatestMajor` (only the .NET 10 shared runtime is installed on this
   machine while the application targets `net8.0-windows`).

---

## Stage 5A - Clinic settings: database, model, DAL and BLL (COMPLETED)

The desktop UI of this stage is deliberately **not** built yet. Stage 5A delivers the
idempotent migration, the models, the DAL and the BLL that the settings screens and the future
public booking API will share. **No API / website was created and no web package was added.**

### Files created

| File | Purpose |
|---|---|
| `Database/05A_ClinicSettings.sql` | Idempotent migration: new `Clinics` columns, `ClinicMedia`, `ClinicScheduleShift`, `Patients.Source`, `Appointments.Source`, updated appointment status CHECK. |
| `Models/ClinicMedia.cs` | One public gallery image: `MediaID`, `ClinicID`, `SortOrder` (1â€“4), `FileName`, `ContentType`, `FileData`, `UploadedAt`, `StoredSize`, `FileSizeBytes`, `HasFileData`. |
| `Models/ClinicScheduleShift.cs` | One shift: `ShiftID`, `ClinicID`, `DayOfWeek` (0 = Sunday â€¦ 6 = Saturday), `ShiftNumber` (1/2), `OpenTime`, `CloseTime`, `Duration`, `IsValid`, `Contains`, `Clone`. Constants `FirstShift` / `SecondShift`. |
| `Models/ClinicImage.cs` | Binary image holder for the logo / doctor photo: `Data`, `ContentType`, `HasImage`, `SizeBytes`, `Empty`. |
| `Models/ClinicPublicProfile.cs` | Read-only public snapshot for the future booking API: general data, location / Google data, prices, doctor profile, schedule metadata, gallery metadata. No binary data, no patient or financial data. |
| `Models/RecordSources.cs` | `Internal` / `Web` constants, `All`, `IsValid`, `Normalize`, `ToDisplayKey`. |
| `DAL/ClinicSettingsDAL.cs` | All Stage 5A SQL: section reads / updates, logo and doctor photo binary access, schedule replace in one transaction, media CRUD with `DATALENGTH`, clinic existence, public profile read. |
| `BLL/ClinicSettingsBLL.cs` | Validation, permissions, clinic resolution, audit and public-profile orchestration for every section. |

### Files modified

| File | Change |
|---|---|
| `Models/Clinic.cs` | Added `AddressText`, `LogoContentType`, `LogoData`, `HasLogo`, `GoogleMapsUrl`, `Latitude`, `Longitude`, `GooglePlaceId`, `GoogleRating`, `GoogleReviewCount`, `GoogleRatingSyncedAt`, `ExamPrice`, `FollowUpPrice`, `SlotMinutes`, `DoctorBio`, `DoctorSpecialty`, `DoctorExperience`, `DoctorPhotoContentType`, `DoctorPhotoData`, `HasDoctorPhoto`. No existing member renamed. |
| `Models/Appointment.cs` | Added status `PendingConfirmation`, `Source`, `IsPendingConfirmation`, `IsWebSource`, `SourceDisplayKey`. `StatusDisplayKey` now resolves the new status too. |
| `Models/Patient.cs` | Added `Source`, `IsWebSource`, `SourceDisplayKey`. |
| `DAL/PatientDAL.cs` | Reads and inserts `Source`; existing updates never change it. |
| `DAL/AppointmentDAL.cs` | Reads and inserts `Source`; the update statement deliberately does **not** touch it. |
| `BLL/AuditBLL.cs` | Added `ActionClinicSettingsUpdated = "ClinicSettingsUpdated"`. |
| `Helpers/Localization.cs` | Added the clinic-settings, pending-confirmation, source and audit-action keys (see below). |
| `PROGRESS.md` | This section. |

### Database changes (`Database/05A_ClinicSettings.sql`)

The script is **idempotent** and was executed **twice** successfully on `ClinicDB`.

* `dbo.Clinics` added when missing: `Phone`, `LogoData VARBINARY(MAX)`, `LogoContentType NVARCHAR(100)`,
  `AddressText NVARCHAR(500)`, `GoogleMapsUrl NVARCHAR(500)`, `Latitude DECIMAL(9,6)`,
  `Longitude DECIMAL(9,6)`, `GooglePlaceId NVARCHAR(200)`, `GoogleRating DECIMAL(2,1)`,
  `GoogleReviewCount INT`, `GoogleRatingSyncedAt DATETIME2(0)`, `ExamPrice DECIMAL(10,2)`,
  `FollowUpPrice DECIMAL(10,2)`, `SlotMinutes INT NOT NULL DEFAULT 15`,
  `DoctorBio NVARCHAR(MAX)`, `DoctorSpecialty NVARCHAR(200)`, `DoctorExperience NVARCHAR(MAX)`,
  `DoctorPhotoData VARBINARY(MAX)`, `DoctorPhotoContentType NVARCHAR(100)`.
* Check constraints: `CK_Clinics_SlotMinutes` (5â€“120), `CK_Clinics_GoogleRating` (0â€“5),
  `CK_Clinics_GoogleReviewCount` (>= 0).
* `dbo.ClinicMedia`: `PK_ClinicMedia`, FK to `Clinics` with `ON DELETE CASCADE`,
  `UQ_ClinicMedia_Clinic_SortOrder`, `CK_ClinicMedia_SortOrder` (1â€“4),
  `CK_ClinicMedia_ContentType` (`image/jpeg` / `image/png`), `IX_ClinicMedia_ClinicID`.
* `dbo.ClinicScheduleShift`: `PK_ClinicScheduleShift`, FK cascade,
  `UQ_ClinicScheduleShift_Clinic_Day_Shift`, `CK_ClinicScheduleShift_DayOfWeek` (0â€“6),
  `CK_ClinicScheduleShift_ShiftNumber` (1/2), `CK_ClinicScheduleShift_Times` (`CloseTime > OpenTime`),
  `IX_ClinicScheduleShift_ClinicID`. Legacy `dbo.ClinicSchedule` rows are migrated into shift 1
  only for clinics that have no shift rows yet; the old table is never dropped.
* `dbo.Appointments.Source NVARCHAR(10) NOT NULL DEFAULT 'Internal'` and
  `dbo.Patients.Source NVARCHAR(10) NOT NULL DEFAULT 'Internal'`, both with a CHECK
  (`Internal` / `Web`) and an index `(ClinicID, Source, â€¦)`.
* `CK_Appointments_Status` now allows `PendingConfirmation` in addition to the existing values.

### Public API added

```csharp
// DAL/ClinicSettingsDAL.cs - every statement is parameterized and filters by ClinicID.
Task<Clinic?> GetGeneralAsync(int clinicId);
Task<int>     UpdateGeneralAsync(Clinic clinic);
Task<Clinic?> GetLocationAsync(int clinicId);
Task<int>     UpdateLocationAsync(Clinic clinic);
Task<Clinic?> GetPricesAsync(int clinicId);
Task<int>     UpdatePricesAsync(Clinic clinic);
Task<Clinic?> GetDoctorProfileAsync(int clinicId);
Task<int>     UpdateDoctorProfileAsync(Clinic clinic);
Task<ClinicImage?> GetLogoAsync(int clinicId);
Task<int>          UpdateLogoAsync(int clinicId, byte[]? data, string? contentType);
Task<ClinicImage?> GetDoctorPhotoAsync(int clinicId);
Task<int>          UpdateDoctorPhotoAsync(int clinicId, byte[]? data, string? contentType);
Task<List<ClinicScheduleShift>> GetScheduleAsync(int clinicId);
Task<int>                       ReplaceScheduleAsync(int clinicId, IReadOnlyList<ClinicScheduleShift> shifts);
Task<List<ClinicMedia>> GetMediaListAsync(int clinicId);
Task<ClinicMedia?>      GetMediaFileAsync(int clinicId, int mediaId);
Task<int>               CountMediaAsync(int clinicId);
Task<bool>              MediaSortOrderExistsAsync(int clinicId, int sortOrder, int? excludeMediaId = null);
Task<int>               InsertMediaAsync(ClinicMedia media);
Task<int>               UpdateMediaAsync(ClinicMedia media);
Task<int>               DeleteMediaAsync(int clinicId, int mediaId);
Task<bool>              ClinicExistsAsync(int clinicId);
Task<ClinicPublicProfile?> GetPublicProfileAsync(int clinicId);

// BLL/ClinicSettingsBLL.cs - permissions, validation and audit.
const int    MaxMediaImages = 4;
const long   MaxImageSizeBytes = 2 * 1024 * 1024;
const int    MaxAddressTextLength = 500;
const int    MaxMapsUrlLength = 500;
const int    MaxPlaceIdLength = 200;
const int    MaxSpecialtyLength = 200;
const int    MaxProfileTextLength = 4000;
const int    MaxMediaFileNameLength = 255;
const int    MinSlotMinutes = 5;
const int    MaxSlotMinutes = 120;
const int    DefaultSlotMinutes = 15;
const decimal MaxPrice = 99999999.99m;
static readonly TimeSpan MinShiftDuration;   // 5 minutes
static readonly TimeSpan DefaultOpenTime;    // 08:00
static readonly TimeSpan DefaultCloseTime;   // 21:45

Task<ServiceResult<Clinic>> GetGeneralAsync(int? targetClinicId = null);
Task<ServiceResult<Clinic>> SaveGeneralAsync(Clinic clinic, int? targetClinicId = null);
Task<ServiceResult<Clinic>> GetLocationAsync(int? targetClinicId = null);
Task<ServiceResult<Clinic>> SaveLocationAsync(Clinic clinic, int? targetClinicId = null);
Task<ServiceResult<Clinic>> GetPricesAsync(int? targetClinicId = null);
Task<ServiceResult<Clinic>> SavePricesAsync(Clinic clinic, int? targetClinicId = null);
Task<ServiceResult<Clinic>> GetDoctorProfileAsync(int? targetClinicId = null);
Task<ServiceResult<Clinic>> SaveDoctorProfileAsync(Clinic clinic, int? targetClinicId = null);
Task<ServiceResult<ClinicImage>> GetLogoAsync(int? targetClinicId = null);
Task<ServiceResult> SaveLogoAsync(byte[]? data, string? declaredContentType = null, int? targetClinicId = null);
Task<ServiceResult> ClearLogoAsync(int? targetClinicId = null);
Task<ServiceResult<ClinicImage>> GetDoctorPhotoAsync(int? targetClinicId = null);
Task<ServiceResult> SaveDoctorPhotoAsync(byte[]? data, string? declaredContentType = null, int? targetClinicId = null);
Task<ServiceResult> ClearDoctorPhotoAsync(int? targetClinicId = null);
Task<ServiceResult<List<ClinicScheduleShift>>> GetScheduleAsync(int? targetClinicId = null);
Task<ServiceResult<List<ClinicScheduleShift>>> GetEffectiveScheduleAsync(int clinicId);
Task<ServiceResult<List<ClinicScheduleShift>>> SaveScheduleAsync(IReadOnlyList<ClinicScheduleShift>? shifts, int? targetClinicId = null);
List<ClinicScheduleShift> CreateDefaultSchedule(int clinicId = 0);
Task<ServiceResult<List<ClinicMedia>>> GetMediaListAsync(int? targetClinicId = null);
Task<ServiceResult<ClinicMedia>> GetMediaFileAsync(int mediaId, int? targetClinicId = null);
Task<ServiceResult<ClinicMedia>> AddMediaAsync(string? fileName, byte[]? data, int? sortOrder = null, int? targetClinicId = null);
Task<ServiceResult<ClinicMedia>> UpdateMediaAsync(ClinicMedia media, int? targetClinicId = null);
Task<ServiceResult> DeleteMediaAsync(int mediaId, int? targetClinicId = null);
Task<ServiceResult<ClinicPublicProfile>> GetPublicProfileAsync(int clinicId);
ServiceResult ValidateGeneral(Clinic? clinic);
ServiceResult ValidateLocation(Clinic? clinic);
ServiceResult ValidatePrices(Clinic? clinic);
ServiceResult ValidateDoctorProfile(Clinic? clinic);
ServiceResult ValidateSchedule(IReadOnlyList<ClinicScheduleShift>? shifts);
ServiceResult ValidateImage(byte[]? data, string? declaredContentType, out string? detectedContentType);
string? DetectImageContentType(byte[]? data);
string? NormalizeContentType(string? contentType);
```

### Behaviour and rules

* **Permission**: every section read / save requires
  `Permission.SettingsManage` (Doctor and SuperAdmin already have it; a Receptionist does not).
* **Clinic resolution**: a Doctor is pinned to `Session.ClinicID`; a clinic id passed by the UI is
  ignored. A SuperAdmin has no clinic and must pass the target `ClinicID`; without it the BLL
  returns `clinicsettings.targetRequired`. Every DAL statement still filters by that one id.
* **General information**: name required and globally unique (reuses `ClinicDAL.NameExistsAsync`);
  address max 255, address text max 500, phone max 30. `LogoPath` is never modified.
* **Location**: map URL optional but must start with `https://` and be at most 500 characters;
  latitude âˆ’90â€¦90, longitude âˆ’180â€¦180, rating 0â€¦5, review count â‰¥ 0.
* **Prices**: exam / follow-up price optional but 0â€¦99,999,999.99; slot length 5â€¦120 minutes.
* **Doctor profile**: specialty max 200; bio / experience max 4,000 characters in the BLL
  (the database columns are `NVARCHAR(MAX)`).
* **Logo / doctor photo**: empty bytes clear the image; otherwise JPG / PNG only, maximum 2 MB,
  detected from the magic bytes (`89 50 4E 47 0D 0A 1A 0A` for PNG, `FF D8 FF` for JPEG).
  A declared content type that contradicts the bytes is rejected. The stored content type is
  always the detected one.
* **Schedule**: at most 14 rows; `DayOfWeek` 0â€“6; shift number 1 or 2; no overnight shift
  (`00:00 <= Open < Close < 24:00`); each shift lasts at least 5 minutes; no duplicate
  day / shift; shift 2 must start after shift 1 ends. An empty list is valid and means
  "not configured". `GetEffectiveScheduleAsync` then returns the legacy default
  **every day 08:00â€“21:45**. The replacement is one SQL transaction.
* **Media**: at most 4 images per clinic; order 1â€“4 and unique per clinic; JPG / PNG, maximum
  2 MB, magic bytes checked; file name reduced to its name part and limited to 255 characters.
  When `sortOrder` is omitted the lowest free order is used. Updating without bytes keeps the
  stored bytes. Every read / write is clinic-scoped, so a clinic can never touch another
  clinic's gallery.
* **Audit**: every save writes one `ClinicSettingsUpdated` row with the target clinic, the user,
  `TableName = 'Clinics'` and a short text description. **Binary bytes are never written to the
  audit log.**
* **Public profile**: `GetPublicProfileAsync` is the future booking API read model. It returns
  only public fields plus the effective schedule / gallery metadata and deliberately has no
  desktop permission check.

### Localization keys added

45 `clinicsettings.*` keys (section titles, saved / cleared messages, permission and target
errors, image / media rules, URL / coordinate / rating / price / slot ranges, schedule rules,
hints) plus:

* `appointments.status.pendingConfirmation`
* `source.internal`, `source.web`
* `audit.action.ClinicSettingsUpdated`

`Localization` now holds **975** seed keys (Arabic + English), 0 duplicate keys.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (Debug, `net8.0-windows`) | **0 errors, 0 warnings** |
| `Database/05A_ClinicSettings.sql` executed twice on `ClinicDB` | Success both times; all new columns / tables / constraints present |
| Functional harness `%TEMP%\opencode\ClinicSettingsHarness` against the real `ClinicDB` | **83/83 checks passed, 0 failures** |
| Cleanup | `Clinics` restored from a pre-test snapshot; `ClinicMedia` / `ClinicScheduleShift` test rows deleted; all `ClinicSettingsUpdated` audit rows deleted; `AuditLog` back to its 294 baseline rows |

The harness covered:

* SuperAdmin / Doctor / Receptionist permissions and the SuperAdmin target-clinic rule;
* save + reload of the general, location, price and doctor-profile sections;
* validation of empty names, long text, non-https URL, out-of-range coordinates, rating, review
  count, negative prices, slot 4 / 121 minutes and long profile text;
* logo and doctor photo save / load / clear, PNG and JPEG magic-byte detection, fake image
  rejection, declared-type mismatch and the 2 MB limit;
* empty schedule default (7 days 08:00â€“21:45), a valid two-shift day, overlap, duplicate,
  reversed times, 4-minute shift, day 7, shift 3 and more than 14 rows;
* four gallery images, the 5th-image refusal, invalid / oversized images, duplicate display
  orders, metadata-only update, byte loading and delete;
* **isolation between clinic 1 and clinic 1021** in both directions (SuperAdmin and a Doctor
  passing another clinic id), including cross-clinic gallery read / delete refusal;
* the public profile of both clinics (values, schedule, media, independent data, unknown id);
* audit rows for the target clinic and user, no oversized / binary details, and the new action
  visible to the audit viewer.

### Assumptions made in Stage 5A

1. **The existing `Permission.SettingsManage` is the gate**; no new permission value was added,
   so the role matrix stays in one place and the Receptionist remains excluded.
2. **SuperAdmin must pass the target clinic id**; Doctor calls are always forced to
   `Session.ClinicID`. `ClinicID = 0` / null is never treated as "all clinics".
3. **`LogoPath` is kept untouched**; the new binary logo lives in `LogoData` and the two are
   intentionally independent.
4. **4,000 characters** is the BLL limit for the free doctor bio / experience while the columns
   are `NVARCHAR(MAX)`; this is a UI sanity limit that can be raised without a migration.
5. **Google rating 0â€“5 and review count â‰¥ 0** are also enforced by database CHECK constraints
   in addition to the BLL.
6. **`PendingConfirmation` is accepted by the database and the model but no desktop flow
   creates or transitions it yet**; it is reserved for the future web booking API.
7. **`Source` is `Internal` for every existing row** and for every desktop insert. The existing
   update statements never change it.
8. **The gallery limit of 4** is enforced by the BLL **and** by the unique order / 1â€“4 CHECK
   constraints; the BLL also counts the rows before inserting.
9. **The public profile read has no screen permission** because it exposes only public data and
   is the future booking API read model. It still takes an explicit clinic id and never returns
   patient, user or financial data.
10. **The default schedule** remains the legacy behaviour 08:00â€“21:45 on every day when the
    clinic has no shift row, matching the existing appointment rules.
11. **`Database/05A_ClinicSettings.sql` includes `USE ClinicDB`** so it also works when
    `sqlcmd` is started without `-d`. It adds objects only and never edits
    `Database/01_CreateDatabase.sql`.
12. **No new NuGet package, no web project and no API** were added; the desktop application
    still uses raw `Microsoft.Data.SqlClient` only.
13. **The temporary harness is not part of the solution.** It lives in
    `%TEMP%\opencode\ClinicSettingsHarness`, references `ClinicManagement.csproj`, and was run
    with `DOTNET_ROLL_FORWARD=LatestMajor` (only the .NET 10 shared runtime is installed while
    the application targets `net8.0-windows`).
14. **No existing class, method, property, database column or localization key was renamed.**

---

## Stage 5B - Settings screen UI, shared appointment slots and invoice price prefill (COMPLETED)

This stage builds the desktop UI of the Stage 5A clinic settings, introduces ONE
shared slot engine used by the booking dialog (and by the future public booking
API), and pre-fills the invoice fee from the clinic prices.

### Files created

| File | Purpose |
|---|---|
| `Models/ClinicSlot.cs` | Slot read model: `SlotStatus` (`Free`, `Booked`, `Past`, `DayOff`), `ClinicSlot`, `ClinicDaySlots` (counters / first free / `IsFull`) and `SlotSearchResult` (original day, suggested day, reason key). |
| `BLL/SlotService.cs` | Single source of truth for the slots of one doctor: builds them from `ClinicScheduleShift` + `Clinics.SlotMinutes` + the active appointments of the day, exposes the shared `BlocksSlot` / `Overlaps` rules and the "nearest free day" search. |

### Files modified

| File | Change |
|---|---|
| `UI/SettingsControl.cs` | Rewritten as grouped cards, each with its own Save button (personal, clinic information, logo, working schedule, slot length, doctor profile + photo, website images, location, prices, Google rating, printing, recovery key, backup). Images are previewed, validated and saved per card; the 7-day schedule is a grid with day-off and optional second shift; the screen is fully scrollable and re-localized at runtime. `TitleKey` remains `"settings.title"`. |
| `UI/AppointmentForm.cs` | The fixed 08:00-21:45 time list is replaced by the slots of `SlotService`. Only free slots (and the stored time of the appointment being edited) can be selected; booked entries show the patient name, past entries show "Past", a day off shows "Day off". The initial day uses the smart default with an explanatory hint. |
| `UI/InvoiceForm.cs` | On load, the examination fee is pre-filled from the clinic prices according to the visit type of the appointment (still editable, never overrides a value already typed). |
| `BLL/AppointmentBLL.cs` | Double-booking guard now uses `SlotService.GetSlotMinutesAsync` + `SlotService.Overlaps` (a 30-minute clinic blocks 10:00 and 10:15). Private `IsSlotTakenAsync` replaced the old exact-time check. |
| `BLL/InvoiceBLL.cs` | New `GetDefaultExamFeeAsync(string? visitType)` reading `ExamPrice` / `FollowUpPrice`. |
| `DAL/AppointmentDAL.cs` | New `GetDoctorDayAsync(int clinicId, int doctorId, DateTime date)`: light, parameterized, clinic-filtered day read used by `SlotService`. |
| `DAL/ClinicSettingsDAL.cs` | `AddressText` added to the location read / update (`LocationColumns`, `MapLocation`, `UpdateLocationAsync`). |
| `BLL/ClinicSettingsBLL.cs` | `ValidateLocation` validates `AddressText` length; `SaveLocationAsync` normalizes it. |
| `Helpers/Localization.cs` | 82 new Arabic / English keys for the new screen, the day names, the slot states and the smart-default reasons. |
| `PROGRESS.md` | This section. |

### Public API added

```csharp
// Models/ClinicSlot.cs
public enum SlotStatus { Free, Booked, Past, DayOff }
public sealed class ClinicSlot            // ClinicID, DoctorID, Date, StartTime, EndTime, Status,
                                          // AppointmentID?, PatientName?, AppointmentStatus?,
                                          // IsFree / IsBooked / IsPast / IsDayOff,
                                          // StartDateTime, StatusDisplayKey
public sealed class ClinicDaySlots        // Slots, IsDayOff, SlotMinutes, FreeCount, BookedCount,
                                          // PastCount, FirstFreeSlot, HasFreeSlot, IsFull
public sealed class SlotSearchResult      // Original, Suggested?, ReasonKey?, HasSuggestion, Found

// BLL/SlotService.cs
public const int DefaultSearchDays = 14;
public const int MaxSearchDays     = 60;

public static Task<ServiceResult<ClinicDaySlots>> GetSlotsAsync(int clinicId, int doctorId, DateTime date);
public static Task<ServiceResult<ClinicDaySlots>> GetSlotsAsync(DateTime date, int? doctorId = null);
public static Task<ServiceResult<SlotSearchResult>> SuggestAsync(int clinicId, int doctorId, DateTime fromDate,
                                                                 int searchDays = DefaultSearchDays);
public static Task<ServiceResult<SlotSearchResult>> SuggestAsync(DateTime fromDate, int? doctorId = null,
                                                                 int searchDays = DefaultSearchDays);
public static bool BlocksSlot(string? status);
public static bool Overlaps(DateTime appointmentStart, int slotMinutes, TimeSpan slotStart, TimeSpan slotEnd);
public static Task<int> GetSlotMinutesAsync(int clinicId);
public static Task<ServiceResult<List<ClinicScheduleShift>>> GetDayShiftsAsync(int clinicId, DayOfWeek day);

// BLL/InvoiceBLL.cs
public static Task<ServiceResult<decimal?>> GetDefaultExamFeeAsync(string? visitType);

// DAL/AppointmentDAL.cs
public static Task<List<Appointment>> GetDoctorDayAsync(int clinicId, int doctorId, DateTime date);
```

The explicit-id overloads of `SlotService` deliberately have **no screen permission
check**: they are the read model the future website / API will call. The desktop
screens use the session overloads, which require `Permission.AppointmentsView`,
take the clinic from `Session.ClinicID` and default the doctor to the logged-in user.

### Slot rules (single source of truth)

* A weekday without a `ClinicScheduleShift` row is a **day off**. A clinic with no
  row at all keeps the legacy behaviour (08:00-21:45 every day).
* Slots are generated per shift with `Clinics.SlotMinutes` (5-120, default 15) and
  only when a whole slot fits before the closing time.
* `Booked`, `CheckedIn`, `Completed` and `PendingConfirmation` occupy a slot;
  `Cancelled` and `NoShow` free it again.
* Overlap is half-open `[slotStart, slotEnd)` using the clinic slot length, so a
  30-minute appointment at 10:00 blocks 10:00 and 10:15.
* An occupying appointment wins over "past": a past appointment that is still
  Booked / CheckedIn / Completed is shown as **Booked** with its patient name.
* Past dates and today's slots whose start is already behind the current time are
  **Past** and cannot be selected.

### Smart default (nearest free day)

`SuggestAsync` inspects the requested day and returns:

| Requested day | `ReasonKey` | Result |
|---|---|---|
| has a free slot | `null` | the same day, no message |
| day off | `slots.reasonDayOff` | nearest next day with a free slot |
| all slots over | `slots.reasonPast` | nearest next day with a free slot |
| fully booked | `slots.reasonFull` | nearest next day with a free slot |
| no free day in the window | reason of the original day | `Suggested = null` + `slots.noSuggestion` |

The booking dialog applies this only when it opens a **new** appointment. Changing
the doctor or the day afterwards reloads that day and shows a hint
(`slots.daySummary`, `slots.dayOffHint`, `slots.noFreeSlot`) but never moves the
date silently.

### Settings screen layout

The screen is a scrollable list of independent cards, each with its own Save
button (saving one card never touches another section):

1. **Personal** - theme, language, time format (all roles).
2. **Clinic information** - name, phone, short address.
3. **Clinic logo** - preview, choose / save / remove (JPG or PNG, max 2 MB).
4. **Working schedule** - one row per day: day off, shift 1, optional second shift.
5. **Appointment duration** - slot length 5-120 minutes.
6. **Doctor profile** - specialty, bio, experience + doctor photo.
7. **Website images** - up to 4 ordered slots, each with preview / choose / replace / remove.
8. **Location** - detailed address, Maps URL, latitude, longitude, Place ID.
9. **Prices** - examination and follow-up price (invoice default).
10. **Google rating** - stored rating / reviews / last sync (read-only) + manual values,
    with a note that automatic sync comes later.
11. Printing, recovery key and backup keep their own cards and Save buttons.

The clinic cards are hidden for a user without `Permission.SettingsManage` and for
a SuperAdmin without a clinic (`HasClinic == false`); a Receptionist therefore only
sees Theme, Language and Time format. `AddressText` belongs to the Location card;
saving the general card preserves it, and saving the location card preserves the
stored Google rating.

### Localization keys added (82)

* Personal / screen: `settings.personalSaved`, `settings.saveCard`
* Clinic / logo: `clinicsettings.addressShort`, `addressText`, `logoTitle`,
  `chooseImage`, `saveLogo`, `savePhoto`, `removeLogo`, `removePhoto`, `noLogo`,
  `noPhoto`, `logoCardHint`, `photoCardHint`, `removeLogoConfirm`,
  `removePhotoConfirm`, `imageSelected`, `logoPending`, `photoPending`
* Schedule: `clinicsettings.dayOff`, `shift1`, `shift2`, `secondShift`,
  `scheduleCardHint`, `scheduleAllOff`, `day.sunday` ... `day.saturday`
* Slot length: `clinicsettings.slotTitle`, `slotMinutes`, `slotCardHint`
* Doctor profile: `clinicsettings.specialty`, `bio`, `experience`, `doctorCardHint`
* Website images: `clinicsettings.mediaTitle`, `mediaSlot`, `mediaEmpty`,
  `mediaChoose`, `mediaReplace`, `mediaRemove`, `mediaRemoveConfirm`, `mediaCardHint`
* Location: `clinicsettings.mapsUrl`, `latitude`, `longitude`, `placeId`, `locationCardHint`
* Prices: `clinicsettings.examPrice`, `followUpPrice`, `pricesCardHint`
* Google: `clinicsettings.googleTitle`, `ratingStored`, `reviewCountStored`,
  `lastSync`, `neverSynced`, `autoSyncNote`, `manualRating`, `manualReviewCount`,
  `googleSaved`, `googleNone`
* Slots: `slots.status.free`, `status.booked`, `status.past`, `status.dayOff`,
  `bookedWith`, `dayOffHint`, `noFreeSlot`, `selectFreeOnly`, `reasonDayOff`,
  `reasonPast`, `reasonFull`, `suggestedDay`, `noSuggestion`, `daySummary`,
  `timeRequired`, `loading`
* Common: `common.jpgPngFilter`

`Localization` now holds **1 057** seed keys (Arabic + English), **0 duplicate keys**.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (Debug, `net8.0-windows`) | **0 errors, 0 warnings** |
| Functional harness `%TEMP%\opencode\SlotHarness` against the real `ClinicDB` | **48/48 checks passed, 0 failures** |
| Cleanup | `SlotMinutes` of clinic 1021 restored to 15; test schedule rows, test patient and test appointments deleted; `Appointments` back to its 21 baseline rows |

The harness covered:

* `BlocksSlot` for Booked / CheckedIn / Completed / PendingConfirmation and the
  freeing statuses Cancelled / NoShow;
* `Overlaps` at the exact boundary and with a 30-minute appointment;
* a two-shift day with 30-minute slots (6 + 4 slots, 09:30 booked with the patient
  name, second shift 17:00-18:30);
* a one-shift day with 20-minute slots (6 slots, all free);
* a weekday without a shift (day off, no slots);
* a clean past date (all slots Past, no free slot);
* smart default: day off -> next free day, past day -> `reasonPast` and no
  suggestion inside 14 days / a suggestion inside 60 days, fully booked ->
  `reasonFull` and another day, usable day -> no move;
* Cancelled appointment frees its slot again.

### Assumptions made in Stage 5B

1. **No new permission values**; the existing `Permission.SettingsManage` gates the
   clinic cards and `Permission.AppointmentsView` gates the session slot overloads.
2. **Booked wins over Past**: a past appointment that still occupies its slot is
   reported as Booked (with the patient name), not as Past, because it is real data.
3. **`PendingConfirmation` blocks a slot** (reserved for the future website);
   `Cancelled` and `NoShow` free it.
4. **Empty schedule means "not configured"**: the legacy default 08:00-21:45 is
   used, matching Stage 5A and the previous booking dialog.
5. **The smart default only runs for a new appointment**; changing the doctor or
   date later reloads the day without silently changing it.
6. **Search window** is 14 days by default and is clamped to 60 days.
7. **Editing an appointment** keeps its own stored time selectable even when the
   slot is reported Booked by that same appointment; a legacy time outside the slot
   grid is added as an extra selectable entry. A time booked by another appointment
   is not selectable.
8. **Non-free entries** are owner-drawn in gray; clicking one reverts to the last
   valid time and shows `slots.selectFreeOnly`.
9. **Invoice prefill** happens only when the fee is still 0, uses the appointment
   visit type (exam price when there is no appointment) and never overrides a value
   already typed by the user; 0 / unset means "no default".
10. **Saving one settings card never writes another section**: the location card
    preserves the stored Google rating, the general card preserves `AddressText`,
    the prices card preserves `SlotMinutes`, and the slot card preserves both prices.
11. **Website images are saved per slot** (choose / replace / remove) instead of a
    card-level Save, because each slot is an independent row with its own order.
12. **No new NuGet package** and no new SQL script were added in this stage; the
    database objects are the Stage 5A ones.
13. **No existing class, method, property, database column or localization key was
    renamed.** `SettingsControl.TitleKey` is still `"settings.title"`.
14. **The harness is not part of the solution**: it lives in
    `%TEMP%\opencode\SlotHarness`, references `ClinicManagement.csproj` and was run
    with `DOTNET_ROLL_FORWARD=LatestMajor` (only the .NET 10 shared runtime is
    installed while the application targets `net8.0-windows`).



## Change request part B - Queue date from the appointment and patient files in the patient dialog (COMPLETED)

### Files created

* `Database/06_InvoiceQueueFromAppointment.sql` - idempotent `CREATE OR ALTER`
  of `dbo.usp_CreateInvoice`; the queue date of a linked invoice is the
  appointment date (read with `UPDLOCK, HOLDLOCK` inside the transaction), while
  an invoice without an appointment uses the optional `@QueueDate` or today.
  `Database\01_CreateDatabase.sql` was intentionally left untouched.

### Files modified

* `BLL/InvoiceBLL.cs` - `CreateAsync` passes `null` for a linked appointment
  (the server derives the date) and an optional `QueueDate` only for unlinked
  invoices; comments document the rule.
* `DAL/InvoiceDAL.cs` - documentation of the `queueDate` parameter semantics
  (the DAL already sent `@QueueDate`; no query change was needed).
* `UI/InvoiceForm.cs` - the linked-appointment hint now shows the queue date
  that will be used (`billing.queueFromAppointment`) and the hint row is taller.
* `UI/InvoicePrinter.cs` - the 80 mm receipt now prints the queue date next to
  the invoice date; the A4 page already printed invoice date, queue date and
  queue number.
* `Helpers/PermissionService.cs` - `AppModule.PatientFiles` removed from
  `ModuleMap`, so the module is no longer in the side navigation of any role.
  The enum, permissions, DAL/BLL and `PatientFilesControl` were kept (no renames).
* `BLL/PatientFileBLL.cs` - new `UploadBytesAsync` stores an in-memory file
  with the same size / extension / magic-byte / clinic / audit rules as
  `UploadAsync`.
* `UI/PatientFilesPanel.cs` - new pending-file mode used by a NEW patient
  (validate + keep bytes in memory, add / remove, save after the insert), while
  the profile Files tab keeps using the normal database mode.
* `UI/PatientForm.cs` - collapsible "Patient files" section under Allergies,
  visible only with `Permission.PatientFilesView` (hidden for Receptionists);
  the dialog body scrolls so the section fits on small screens; pending files
  are uploaded immediately after a successful `PatientBLL.CreateAsync`.
* `Helpers/Localization.cs` - 9 new Arabic / English keys (see below).
* `UI/BillingControl.cs` - no code change: the grid already showed
  `InvoiceDate`, `QueueDate` and `DailyQueueNumber` with localized headers.

### Database changes (`Database/06_InvoiceQueueFromAppointment.sql`)

`dbo.usp_CreateInvoice` keeps the same signature and the same concurrency
mechanism (`MERGE dbo.DailyQueueCounter WITH (HOLDLOCK)` + `UPDLOCK` read inside
one transaction, 3 attempts on deadlock / duplicate key). Only the queue-date
resolution changed:

| Call | QueueDate used |
|---|---|
| `@AppointmentID` supplied | `CAST(Appointments.AppointmentDate AS DATE)` (always wins, even if `@QueueDate` is supplied) |
| no appointment, `@QueueDate` supplied | `@QueueDate` |
| no appointment, `@QueueDate` NULL | `CAST(SYSDATETIME() AS DATE)` |

`InvoiceID` remains the primary key, `InvoiceDate` remains the creation moment,
and the number is still allocated in invoice creation order inside one queue
date. The script was executed twice on `ClinicDB` (idempotent).

### Public API added

```csharp
// BLL/PatientFileBLL.cs
public static Task<ServiceResult<PatientFile>> UploadBytesAsync(
    int patientId, string? fileName, string? description, byte[]? data);

// UI/PatientFilesPanel.cs
public sealed class PendingFile           // FileName, FileType, Description,
                                          // UploadDate, UploadedByName, FileSizeBytes, Data
public void BeginPendingMode(string? patientName);
public void SetPendingPatientName(string? patientName);
public bool HasPendingFiles { get; }
public Task<ServiceResult> SavePendingAsync(int patientId);
```

No existing class, method or property was renamed or removed.

### Behaviour and rules

1. A future appointment invoiced today receives queue number 1 for the
   appointment's date (not for today), and that date appears in the grid and on
   both printed layouts.
2. Two appointments on the same date are numbered in invoice creation order.
3. Invoices without an appointment keep the old behaviour (today, or an
   explicitly supplied date).
4. "Patient Files" is gone from the side navigation for SuperAdmin, Doctor and
   Receptionist; the Doctor still reaches the files through the patient profile
   Files tab and through the new patient-dialog section.
5. In edit mode the section hosts `PatientFilesPanel` bound to the stored
   patient. In new-patient mode the panel validates JPG / PNG / PDF up to 10 MB,
   keeps the bytes in memory, and uploads them right after the patient row is
   created.
6. A Receptionist does not have `PatientFilesView`, so the section is not even
   built in the dialog.

### Localization keys added (9)

* Billing: `billing.queueFromAppointment`
* Patient dialog: `patients.filesSection`, `patients.filesNewHint`
* Files: `files.addFile`, `files.pendingCount`, `files.pendingListHint`,
  `files.pendingSaved`, `files.pendingPartial`, `files.removePendingConfirm`

`Localization` now holds **1 066** seed keys (Arabic + English), **0 duplicate
keys**.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (Debug, `net8.0-windows`) | **0 errors, 0 warnings** |
| `sqlcmd` migration `06_...sql`, executed twice | both runs succeeded (idempotent) |
| Linked-appointment test (future date, deliberately wrong `@QueueDate`) | **PASS**: queue date = appointment date, numbers 1 then 2 in insertion order |
| Unlinked invoice test (`@QueueDate` NULL) | **PASS**: queue date = today, number = counter + 1 |
| Concurrency: 4 parallel `sqlcmd` sessions x 5 invoices on one queue date | **20 distinct numbers 1-20, 1 queue date** (`2099-12-30`) |
| Permission harness against the built DLL | Receptionist: `PatientFilesView = False`, nav has no `PatientFiles`; Doctor: `PatientFilesView = True`, nav has no `PatientFiles`; EN/AR section and queue-hint keys resolve |
| Cleanup | all `PARTB%` appointments, test invoices and the `2099-12-30` counter removed; test harness kept outside the solution |

### Assumptions made in change request part B

1. **The appointment date always wins.** If a caller supplies `@QueueDate` for an
   invoice linked to an appointment, the procedure ignores it; this keeps the
   appointment and the invoice in the same queue.
2. **InvoiceDate is not changed**: it stays the creation timestamp, while
   `QueueDate` is the business day used for numbering. The grid keeps both columns.
3. **Visibility uses `Permission.PatientFilesView`** (Doctor / SuperAdmin).
   A Receptionist has neither View nor Manage, so the dialog section is skipped.
   New-patient upload additionally requires `PatientFilesManage`.
4. **Pending files are kept in memory** (max 10 MB each, JPG/PNG/PDF, magic
   bytes checked) and saved immediately after `PatientBLL.CreateAsync`. If one
   file fails, the warning is shown and the dialog still closes, because the
   patient already exists and re-saving would create a duplicate; the missing
   file can be added from the profile.
5. **The files section starts expanded** and is collapsible; the dialog body is
   placed in an auto-scroll panel so the extra section does not exceed the screen
   on small displays.
6. **`AppModule.PatientFiles` and `PatientFilesControl` are kept** (no renames or
   deletions); only the `ModuleMap` entry was removed, so the module cannot be
   reached from navigation. `ModuleFactory` keeps its unreachable case.
7. **No new NuGet package** and no change to `01_CreateDatabase.sql`; the new
   procedure ships as migration `06`.
8. **The verification harness is not part of the solution**; it lives in
   `%TEMP%\opencode\partBcheck` and was run with `DOTNET_ROLL_FORWARD=LatestMajor`
   (only the .NET 10 shared runtime is installed while the app targets
   `net8.0-windows`).





---

## UI Modernization Phase (COMPLETED â€” 2026-11-25)

### Goal
Modernize the application's visual foundation so every screen feels airy, calm and
high-readability for doctors and receptionists aged 40+.  All changes are confined to
shared helpers and new controls so existing screens inherit the improvements without
any per-screen rework.

### Files created
| File | Description |
|------|-------------|
| `UI/StatusChip.cs` | Owner-drawn rounded pill for payment / appointment status |
| `UI/MoreActionsButton.cs` | Toolbar overflow button ("More / Ø§Ù„Ù…Ø²ÙŠØ¯") backed by a ContextMenuStrip |

### Files modified
| File | What changed |
|------|-------------|
| `Helpers/UiStyle.cs` | Spacing constants, font upgrades, button/input sizing, focus handlers, `StyleValidationLabel`, `StyleSectionHeader`, `CreateValidationLabel`, `CreateEmptyStatePanel`, `StyleLoadingLabel`, **`RenderGlyphBitmap`** |
| `UI/PlaceholderControl.cs` | Complete rewrite: MDL2 inbox glyph, 19 pt title, muted description, optional primary action button via `SetPrimaryAction(labelKey, onClick)` |
| `UI/MainForm.cs` | `NavWidth` 230â†’250, `BuildNavigation` rewritten with 52 px buttons and GDI+-rendered MDL2 glyphs (`RenderGlyphBitmap`), `ModuleGlyph` switch, `NavGroup` separator logic |
| `Helpers/Localization.cs` | Added 3 new keys: `ui.moreActions`, `ui.loading`, `ui.empty` (total now 1 069 keys) |

### Key implementation decisions / assumptions
1. **Glyph rendering (nav):** `BuildNavigation` now calls `UiStyle.RenderGlyphBitmap(glyph, 20, theme.NavText)`
   and sets `button.Image` + `TextImageRelation.ImageBeforeText`.  The old string-concat approach
   (embedding MDL2 Unicode chars directly into `button.Text`) rendered as boxes because a WinForms
   Button can only use one font.  The GDI+ bitmap approach works with any text font and any theme.
2. **Glyph bitmap disposal:** `button.Image?.Dispose()` is called before assigning a new bitmap in
   `BuildNavigation` (which is called on every language switch) to avoid GDI handle leaks.
3. **Focus highlight:** `StyleTextBox` hooks `GotFocus`/`LostFocus` on TextBox, MaskedTextBox and
   NumericUpDown to set `BackColor = theme.AccentSoft` on focus â€” no click needed.
4. **No NuGet packages added.** `System.Drawing.Imaging` and `System.Drawing.Text` are part of
   `System.Drawing.Common`, already a transitive dependency.
5. **`PlaceholderControl` constructor signature preserved** (`(string titleKey, string? descriptionKey = null)`).

### Verification
| Check | Result |
|-------|--------|
| `dotnet build` (Debug, net8.0-windows) | **0 errors, 0 warnings** |
| `UI/StatusChip.cs` exists | âœ“ |
| `UI/MoreActionsButton.cs` exists | âœ“ |
| `UiStyle.RenderGlyphBitmap` present | âœ“ |
| Localization keys `ui.moreActions`, `ui.loading`, `ui.empty` present | âœ“ |

---

## UI Design Guidelines (reference for all future screens)

### Typography
| Token | Font | Usage |
|-------|------|-------|
| `UiStyle.TitleFont` | Segoe UI 19 pt Bold | One per screen/page â€” the screen heading |
| `UiStyle.SectionHeaderFont` | Segoe UI 13 pt Bold | Inside cards, before a group of fields |
| `UiStyle.HeaderFont` | Segoe UI 12 pt Bold | Dialog titles, header bar text |
| `UiStyle.BoldFont` | Segoe UI 11 pt Bold | Button labels, field labels |
| `UiStyle.DefaultFont` | Segoe UI 11 pt Regular | Body text, grid content |
| `UiStyle.SmallFont` | Segoe UI 10.5 pt Regular | Hints, counters, captions â€” MINIMUM anywhere |
| `UiStyle.SmallBoldFont` | Segoe UI 10.5 pt Bold | Status chips, page labels |

### Spacing scale â€” always use constants, never magic numbers
| Constant | Value | Use |
|----------|-------|-----|
| `UiStyle.SpaceXS` | 8 px | Icon gaps, tight insets |
| `UiStyle.SpaceSM` | 12 px | Label-to-chip padding, small gaps |
| `UiStyle.SpaceMD` | 16 px | Card internal padding, field gaps |
| `UiStyle.SpaceLG` | 24 px | Between cards, toolbar rows |

### Control sizing
- `MinControlHeight = 40 px` â€” apply to every button, text box, combo box, date picker
- `MinButtonWidth  = 110 px` â€” apply to every button
- Button corner radius: **10 px** (`CornerRadius = 10` on `RoundedButton`)

### Button roles (ONE primary per screen)
| Role | `ButtonVisualRole` | Style | Weight |
|------|--------------------|-------|--------|
| Primary | `Primary` | Filled, theme colour | **The** main action â€” only one |
| Secondary | `Secondary` | Outlined / surface | Supporting actions |
| Danger | `Danger` | Soft red, outlined | Destructive â€” NEVER same weight as primary |
| Nav | n/a â€” `StyleNavButton()` | 52 px tall, left-aligned, MDL2 glyph | Side navigation only |
| Link | `Link` | Auto-size, theme colour, no border | In-line text actions |

> [!IMPORTANT]
> **Toolbar rule:** show at most **4 visible buttons** in any toolbar.
> All remaining actions must go into a `MoreActionsButton` ("More / Ø§Ù„Ù…Ø²ÙŠØ¯").

### DataGridView
- Row height: **48 px** (MinimumHeight: 40 px) â€” `UiStyle.StyleGrid()` sets this
- Header height: **40 px**, `BoldFont`
- **No vertical grid lines** â€” `DataGridViewCellBorderStyle.SingleHorizontal` only
- Use `StatusChip` in status columns â€” never rely on `BackColor` alone
- Call `UiStyle.StyleGrid(grid)` on every grid in its `Load`/constructor

### Status chips
Call `StatusChip.SetPaymentStatus(status, text)` or `StatusChip.SetAppointmentStatus(status, text)`.
Never use colored cells without a chip â€” chips are readable by shape + text, not color alone.

### Empty states
Use `UiStyle.CreateEmptyStatePanel(message, actionButton)` or `PlaceholderControl(titleKey, descKey)`.
Always include a primary-action button when the list is empty so the user knows what to do next.

### Validation
- Create with `UiStyle.CreateValidationLabel()` placed **directly below** the field.
- Hidden until validation fires; uses Danger color (calm red), `SmallFont`.
- Field labels go **above** their fields, styled with `UiStyle.StyleFieldLabel(label)`.

### RTL / LTR
- Every UI string must come from `L.T("key")` â€” never hardcoded.
- `L.IsRtl` drives `TextAlign`, `Padding`, nav Dock, etc.
- Call `L.ApplyRtl(this)` in every `Form` and `UserControl` at the end of `ApplyLanguage()`.
- Switching language calls `BuildNavigation()` again, which re-renders glyph bitmaps in the
  current theme colour.

### Cards / page background
- Wrap groups of fields in a panel styled with `UiStyle.StyleCard(panel)`.
- Page (outer) background: `theme.Background` (light neutral, set by the theme system).
- Card background: `theme.CardBackground` (white or near-white).



---

## UI Design Refresh � REVERTED

**Date:** 2026-11-25
All files created or modified by the UI Design Refresh step were reverted.

### Deleted
- UI/StatusChip.cs
- UI/MoreActionsButton.cs

### Restored to pre-redesign versions
| File | Notes |
|---|---|
| UI/DailyQueueControl.cs | Restored to 11/19 version (654 lines) |
| UI/PatientsControl.cs | Restored to 11/19 version (629 lines) |
| UI/AppointmentsControl.cs | Restored to 11/23 version (1048 lines) |
| UI/PatientForm.cs | Restored to flat single-body TableLayoutPanel (13 rows), red StyleDangerLabel allergy warning, BackColor = UiStyle.White, no card panels, no CreateCard()/CreateCardHeader()/LocalizeCardHeaders(), no CardHeaderFont/AllergyBannerBack/AllergyBannerFore |

### Reverted Localization.cs
Removed 4 keys: ui.moreActions, card.basicInfo, card.medicalAlerts, card.notes

### Build result
? 0 errors, 0 warnings

---

## Patients screen - infinite scroll + row hover (COMPLETED)

**Date:** 2026-11-27
**Scope:** `UI/PatientsControl.cs` only (no DAL / BLL / schema changes, no new packages).

### Files modified

| File | Change |
|---|---|
| `UI/PatientsControl.cs` | Pager removed (First / Previous / Next / Last + "page X of Y"), grid bound once to a `BindingList<Patient>` and fed by appended 50-row chunks, scroll / End / PageDown triggers, subtle loading text, fixed total-count label, row hover + gentle selection tint, default selection cleared after every load. |
| `Helpers/Localization.cs` | **2** new AR/EN keys (`patients.totalCount`, `patients.loadingMore`); now **1070** keys. |
| `PROGRESS.md` | This section. |

No public member was renamed or removed; `PatientsControl` still exposes only `TitleKey`.

### Behaviour implemented

* **Infinite scroll** - the grid is bound once to `BindingList<Patient> _rows`; a chunk is
  appended to that list, so the DataGridView adds rows at the end **without a
  `ResetBindings`**, which keeps the scroll position and the user's selection.
* **Triggers** - the next 50 rows are requested when the last **~5** loaded rows are
  visible (`Scroll`, `MouseWheel` checked on the next message-loop turn) or when
  `End` / `PageDown` is pressed on (or near) the last row. The DAL still pages with
  `OFFSET / FETCH NEXT` and `PatientBLL.PageSize = 50`.
* **Never two loads at once** - a single `_loading` flag guards the first chunk and
  every appended chunk; a reset requested while a load runs sets `_pendingReload` and
  runs once afterwards.
* **Search reset** - the 350 ms debounce, `Enter` handling and `_loadVersion` stale
  guard are unchanged; any search change invalidates the running query and replaces the
  list with the first chunk (scroll back to the top, selection cleared).
* **No duplicate rows** - a `HashSet<int> _loadedIds` skips a patient that is already
  in the list (in addition to the deterministic `FullName, PatientID` ordering).
* **Labels** - the pager row is replaced by a footer with a fixed total count
  (`patients.totalCount`, e.g. "120 patients" / "120 مريض") and a subtle
  `patients.loadingMore` text shown only while a chunk is loading.
* **Row hover** - `CellMouseEnter` / `CellMouseLeave` (plus `MouseLeave`) tint the row
  under the mouse with a 6 % theme tint and repaint only that row
  (`InvalidateRow`); moving between cells of the same row keeps the tint.
* **Selection** - this grid uses a gentle 14 % theme tint with dark `TextPrimary`
  text (not the shared dark maroon fill) as `SelectionBackColor`; after the first
  chunk and after every appended chunk the selection / current cell are cleared
  (`ClearSelection` + `CurrentCell = null`, repeated once on the next message-loop
  turn because WinForms can re-create the current cell during the layout pass).
  A row selected by a click or a keyboard navigation is preserved while scrolling
  (`_userSelectedRow`).

### Localization keys added (2 keys -> **1070** total)

| Key | English | Arabic |
|---|---|---|
| `patients.totalCount` | {0} patients | {0} مريض |
| `patients.loadingMore` | Loading more... | جارٍ التحميل... |

`patients.pageSizeHint` and `grid.pageInfo` remain in the dictionary (used / reserved by
other screens) but are no longer used by the patients footer.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` | 0 errors, 0 warnings |
| Temporary harness (outside the solution, deleted afterwards) | **37 checks, 0 failures** |
| 120 test patients inserted into clinic 1 | DAL page 1 = 50, page 2 = 50, page 3 = 20, 120 distinct IDs |
| UI first chunk | 50 rows, "120 patients", no selected row, `CurrentCell = null` |
| Scrolling near the end | chunks appended 50 -> 100 -> 120, scroll position unchanged, no duplicates, no default selection |
| End of data | no further request / rows when all 120 rows are loaded |
| Loading text | visible + localized only while a chunk loads |
| Search reset | list back to 50 rows, selection cleared, total count kept |
| Empty search | 0 rows, `patients.noPatients` |
| Arabic runtime switch | total-count label rendered in Arabic |
| Hover / selection | hover tint applied and removed; selection tint lighter than hover, dark text, different from `UiStyle.GridSelectionBack` |
| Test data cleanup | 120 test patients removed; clinic 1 = 0 patients, clinic 1021 keeps its 27 untouched |

### Assumptions made in this stage

1. **Chunk size stays 50** (`PatientBLL.PageSize`) - the request asked to keep the DAL
   `OFFSET / FETCH` paging unchanged; only the UI stopped showing page controls.
2. **Preloading is harmless** - if the viewport is taller than the loaded chunk, a scroll
   / layout event may preload the next chunk; the guard prevents duplicate work and the
   user simply sees more rows.
3. **Selection is only cleared when the user has not selected a row**; an explicit click
   or keyboard navigation is preserved while chunks are appended.
4. **The gentle selection tint is applied to this grid only** (local
   `DefaultCellStyle` / `AlternatingRowsDefaultCellStyle`); `UiStyle.StyleGrid` and the
   other modules keep the strong maroon selection.
5. **No new NuGet packages, no schema changes, no DAL/BLL changes.**

---

## Shared infinite scroll + theme row hover on every grid (COMPLETED)

**Date:** 2026-11-28
**Scope:** move the patients infinite scroll / hover into one shared helper, use it
on every paged screen, and give every DataGridView the same theme-driven hover.
No new packages, no schema change, no business-rule change, no rename.

### Files created

| File | Contents |
|---|---|
| `Helpers/GridBehavior.cs` | `GridHover` (theme row hover for any grid) + `GridBehavior<T>` (shared infinite scroll, SQL paged or client chunked). |
| `Models/InvoiceTotals.cs` | `InvoiceCount`, `TotalAmount`, `AmountPaid`, `Remaining` (fixed totals bar of the billing screen). |

### Files modified

| File | Change |
|---|---|
| `Helpers/Theme.cs` | `HoverRow` / `SelectedRow` per preset + `GetRowTints` (exact hex values of the spec). |
| `Helpers/UiStyle.cs` | `UiStyle.HoverRow` / `UiStyle.SelectedRow`; `StyleGrid` uses the light `SelectedRow` tint with dark `Theme.Text` (no dark fill) and calls `GridHover.Attach`; `BuildColorMap` maps the two row tints so a live theme switch recolours open grids. |
| `Helpers/Localization.cs` | 5 new AR/EN keys (see below); 1075 keys total. |
| `DAL/InvoiceDAL.cs` | `GetTotalsAsync` — one parameterized aggregate over the whole filtered set (same `FilterWhere`, clinic-scoped). |
| `BLL/InvoiceBLL.cs` | `GetTotalsAsync` — permission + clinic scope + filter normalization. |
| `UI/PatientsControl.cs` | Rewritten on `GridBehavior<Patient>`; local paging / hover code removed. |
| `UI/BillingControl.cs` | Infinite scroll; fixed 4-label totals bar fed by the separate aggregate; no pager. |
| `UI/AppointmentsControl.cs` | Infinite scroll; doctors loaded inside the page loader; fixed count; no pager. |
| `UI/MedicinesControl.cs` | Infinite scroll; fixed count; no pager. |
| `UI/AuditLogControl.cs` | Infinite scroll (100-row chunks = `AuditBLL.PageSize`); fixed count; no pager. |
| `UI/ExpensesControl.cs` | Infinite scroll; fixed period total from the existing `ExpenseBLL.GetTotalAsync`; fixed count; no pager. |
| `UI/UsersControl.cs` | Client-chunked infinite scroll (`UserBLL.GetAllAsync` loaded once, 50-row slices); count + loading labels; no pager. |
| `UI/ClinicsControl.cs` | Client-chunked infinite scroll (`ClinicBLL.GetAllAsync`); count + loading labels; no pager. |
| `PROGRESS.md` | This section. |

### Public API added (nothing renamed / removed)

```csharp
// Helpers/GridBehavior.cs
public sealed class GridHover
{
    public static void Attach(DataGridView? grid);      // idempotent; called by UiStyle.StyleGrid
    public static bool IsAttached(DataGridView grid);
    public static void ResetHover(DataGridView? grid);  // after a list rebuild: no stale tint
}

public sealed class GridBehavior<T> where T : class
{
    public const int ClientChunkSize = 50;
    public const int LoadMoreThresholdRows = 5;

    public GridBehavior(DataGridView grid,
                        Func<int, Task<ServiceResult<PagedResult<T>>>> pageLoader, // SQL paged
                        Func<T, object> keySelector,
                        Action<string>? onError = null,
                        Action? onChanged = null,
                        Action<Exception, string>? onException = null);

    public GridBehavior(DataGridView grid,
                        Func<Task<ServiceResult<List<T>>>> listLoader,             // client chunked
                        Func<T, object> keySelector,
                        Action<string>? onError = null,
                        Action? onChanged = null,
                        Action<Exception, string>? onException = null);

    public BindingList<T> Rows { get; }
    public int TotalCount { get; }
    public int LoadedCount { get; }
    public bool IsLoading { get; }
    public bool IsLoadingMore { get; }
    public bool HasMore { get; }
    public T? SelectedItem { get; }

    public event EventHandler? FirstPageLoaded;
    public event EventHandler? RowsAppended;
    public event EventHandler? LoadingStateChanged;

    public Task ReloadAsync();            // first chunk, resets to the top
    public Task LoadMoreAsync();          // appends the next chunk
    public Task LoadMoreIfNearEndAsync(); // called by scroll / wheel / PageDown / End
}

// Helpers/Theme.cs
public Color HoverRow { get; }
public Color SelectedRow { get; }

// Helpers/UiStyle.cs
public static Color HoverRow { get; }
public static Color SelectedRow { get; }

// DAL/InvoiceDAL.cs
public static Task<InvoiceTotals> GetTotalsAsync(int clinicId, DateTime? dateFrom,
    DateTime? dateTo, string? status, string? method, string? search);

// BLL/InvoiceBLL.cs
public static Task<ServiceResult<InvoiceTotals>> GetTotalsAsync(DateTime? dateFrom,
    DateTime? dateTo, string? status, string? method, string? search);
```

### Behaviour implemented

* **One implementation** — the infinite scroll lives only in `GridBehavior<T>`; every
  paged screen creates one instance and calls `ReloadAsync()` on open / refresh /
  search / filter change. No screen keeps its own `_loadVersion` any more (the
  behaviour owns the version, the page number, the loading flags and the duplicate guard).
* **No pager anywhere** — First / Previous / Next / Last buttons and the
  "page X of Y" label are gone from Patients, Appointments, Billing, Medicines,
  Expenses, Audit log, Users and Clinics (grep: no `_btnFirst`, `_btnPrevious`,
  `_btnNext`, `_btnLast`, `pageInfo`, `GoToPageAsync` left in `/UI`).
* **Chunks** — 50 rows per chunk (the BLL page size), 100 for the audit log
  (`AuditBLL.PageSize`), 50 in memory for Users / Clinics (their BLL has no SQL paging).
  The next chunk is requested when the last ~5 loaded rows are visible
  (`Scroll`, `MouseWheel` on the next message-loop turn, `End` / `PageDown`).
* **Append, never reset** — the grid is bound once to a `BindingList<T>`; a chunk is
  added to that list without `ResetBindings`, so the scroll position and the user's
  selection are preserved. Only the first chunk of a new search resets the list,
  scrolls back to the top and clears the selection.
* **Fixed total count** — `TotalCount` comes from the SQL `COUNT(*)` of the whole
  filtered set (or from the loaded list for Users / Clinics) and feeds the existing
  count labels; it never changes while scrolling.
* **Stale responses are dropped** — a search typed while a chunk is loading sets a
  pending reload; when the in-flight query returns, it is discarded and the new first
  chunk is loaded (the old early `return`s that could swallow the pending reload were
  removed).
* **Billing totals bar** — four fixed labels (count / total / paid / remaining) fed by
  `InvoiceBLL.GetTotalsAsync` (one aggregate over the whole filtered set, with its own
  version guard), so the totals do not change while scrolling. Cancelled invoices are
  counted but their amounts are excluded from the sums.
* **Hover everywhere** — `UiStyle.StyleGrid` calls `GridHover.Attach(grid)`, and all
  17 grid creations go through `StyleGrid`, so Patients, Appointments, Billing,
  Medicines, Expenses, Audit log, Users, Clinics, Daily Queue, Reports,
  Prescriptions (items + history), Patient profile, Patient files, Prescription
  details and Backup all have the same hover with no per-screen code.
* **Hover follows the rows** — the tint is re-detected after a scroll or a reload
  (`BeginInvoke` + `HitTest`), so no stale row keeps a highlight when the list moves
  under a stationary mouse; a rebuild resets the hover state.
* **Theme tints** — Green `#CFEBDD` / `#B7DEC9`, Teal `#CDEBEE` / `#A9DCE0`,
  Graphite `#E3E3E3` / `#CFCFCF`, Slate `#DCE4E8` / `#C3D0D7`,
  Burgundy `#FBE0E7` / `#F5C2D0` (hover / selected). A live theme switch repaints the
  open grids through `ThemeChanged` and the colour remap.
* **Selection** — light `SelectedRow` tint with dark `Theme.Text`, never a dark fill.
  Status colours set per cell in `CellFormatting` (Booked / Paid / Cancelled chips,
  active / inactive text) still win over the row tint, by design.

### Localization keys added (5 keys -> 1075 total)

| Key | English | Arabic |
|---|---|---|
| `grid.loadingMore` | Loading more... | جارٍ التحميل... |
| `billing.summaryCount` | {0} invoice(s) | {0} فاتورة |
| `billing.summaryTotal` | Total: {0} | الإجمالي: {0} |
| `billing.summaryPaid` | Paid: {0} | المدفوع: {0} |
| `billing.summaryRemaining` | Remaining: {0} | المتبقي: {0} |

`grid.pageInfo` stays in the dictionary (reserved) but is no longer displayed.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (ClinicManagement.csproj, Debug) | **0 errors, 0 warnings** |
| Grep for pager remnants in `/UI` (`_btnFirst`, `_btnPrevious`, `_btnNext`, `_btnLast`, `pageInfo`, `GoToPageAsync`) | no match |
| `UiStyle.StyleGrid` call sites | 17 grids, hover attached to all |
| `GridBehavior<T>` usage | Patients, Appointments, Billing, Medicines, Expenses, Audit log (SQL paged) + Users, Clinics (client chunked) |
| Count / loading labels wired | all 8 converted screens (`TotalCount`, `grid.loadingMore`) |
| Live SQL run | not possible in this environment (no SQL Server service, `appsettings.json` has an empty `Server`), so the aggregate was reviewed statically |

### Assumptions made in this stage

1. **Chunk size = the BLL page size** (50; 100 for the audit log). Users and Clinics
   keep their existing unpaged BLL method and are chunked in memory, so no BLL
   behaviour changed.
2. **The behaviour owns the reload version**; converted screens no longer keep a
   local `_loadVersion`. The Daily Queue screen is not paged and keeps its own
   version guard.
3. **Hover never overrides a status colour.** `AppointmentVisuals` / `InvoiceVisuals`
   paint status cells in `CellFormatting` (cell style beats the row style), so only
   plain rows visibly change on hover — this is intentional so the status chips stay
   readable.
4. **Cancelled invoices are counted but not summed** in the billing totals bar.
5. **Selection is cleared after a load, not after a chunk.** An explicit click or
   keyboard navigation is preserved while scrolling.
6. **No database was reachable** (empty server in `appsettings.json`), so this phase
   was verified by build + static review only; no test data was inserted.
7. **Dialog / report grids are not paged** (they show a fixed result set); they get
   the shared hover only.
8. **The old `GridSelectionBack` palette entry is kept** for compatibility but the
   grids no longer use it for selection.



## Change request - Newest-first default sorting and live search without Search buttons (COMPLETED - 2026-12-02)

### Goal

1. Every list screen opens with the newest record first (the DAL owns the order, so it also works with the 50-row chunk loading).
2. The "Search / بحث" button is removed everywhere; the search box filters **while typing** (350 ms debounce, stale-response guard, Enter still works).
3. The Prescriptions patient picker becomes ONE live search box (name / phone / file number) with the results right under it, like the Patients screen.
4. The patient pickers inside the appointment booking and invoice dialogs use the same live search.

No class or public method was renamed; no business rule changed; no package added.

### Files modified

| File | Change |
|---|---|
| `DAL/PatientDAL.cs` | `GetPageAsync` (page + count SQL): `ORDER BY p.CreatedDate DESC, p.PatientID DESC`; patient search now also matches the file number with `CONVERT(NVARCHAR(20), p.PatientID) LIKE @Search`. |
| `DAL/AppointmentDAL.cs` | `GetPageAsync`: `ORDER BY a.AppointmentDate DESC, a.AppointmentID DESC`. |
| `DAL/InvoiceDAL.cs` | `GetPageAsync`: `ORDER BY i.InvoiceDate DESC, i.InvoiceID DESC` (was `QueueDate` / `DailyQueueNumber DESC`). |
| `DAL/UserDAL.cs` | `GetAllAsync`: `ORDER BY u.CreatedDate DESC, u.UserID DESC`. |
| `DAL/ClinicDAL.cs` | `GetAllAsync`: `ORDER BY ClinicID DESC` (the table has no `CreatedDate`). |
| `UI/PatientsControl.cs` | Search button removed; live search kept (debounce + Enter). |
| `UI/AppointmentsControl.cs` | Search button removed; live search kept. |
| `UI/BillingControl.cs` | Search button removed; live search kept. |
| `UI/ExpensesControl.cs` | Search button removed; live search kept. |
| `UI/AuditLogControl.cs` | Search button removed; live search kept. |
| `UI/MedicinesControl.cs` | Search button removed; live search kept (dictionary order stays alphabetical). |
| `UI/UsersControl.cs` | Search button removed; 350 ms debounce timer added (only Enter existed before); timer disposed. |
| `UI/ClinicsControl.cs` | Search button removed; 350 ms debounce timer added; timer disposed. |
| `UI/PatientFilesControl.cs` | Search button removed; debounce + stale-response guard added around its result `ComboBox`. |
| `UI/PatientSearchStepForm.cs` | Patient picker of the booking flow is now live (debounce, version guard, non-busy search so the box is not disabled mid-typing). |
| `UI/AppointmentForm.cs` | Same live patient picker. |
| `UI/InvoiceForm.cs` | Same live patient picker. |
| `UI/PrescriptionsControl.cs` | Redesigned picker: `_cboPatient` replaced by `_txtPatientSearch` + `_lstPatientResults`; `_btnPatientSearch` deleted; result list shown directly under the box and folded away after selection; `ClearPatientSelection(bool clearSearch)` clears box / list / patient / editor (Clear button and after a finished prescription); file number added to `PatientChoice.ToString()`. |
| `Helpers/Localization.cs` | Unused key `common.search` removed; placeholder of Patients / Billing / Appointments / Prescriptions / Patient files now mentions the file number. |

### Default order now produced by SQL (newest first)

| Screen | ORDER BY |
|---|---|
| Patients | `CreatedDate DESC, PatientID DESC` (search: name, phone, file number) |
| Appointments | `AppointmentDate DESC, AppointmentID DESC` |
| Billing | `InvoiceDate DESC, InvoiceID DESC` |
| Prescriptions (history) | `CreatedDate DESC, PrescriptionID DESC` |
| Patient files | `UploadDate DESC, FileID DESC` |
| Expenses | `ExpenseDate DESC, ExpenseID DESC` |
| Audit log | `LogDate DESC, LogID DESC` |
| Users | `CreatedDate DESC, UserID DESC` |
| Clinics | `ClinicID DESC` |
| Medicines dictionary / autocomplete | `TradeNameEn ASC` (alphabetical, unchanged by design) |
| Daily Queue | queue number ascending (unchanged by design) |

### Localization keys

* Removed: `common.search` (nothing references it any more - validated by grep).
* Text changed (keys unchanged): `patients.searchPlaceholder`, `billing.searchPlaceholder`,
  `appointments.searchPlaceholder`, `prescriptions.searchPlaceholder`,
  `files.searchPlaceholder` - now "Search by ... phone or file number...".
* `common.searchPlaceholder`, `booking.searchPlaceholder`, `medicines.searchPlaceholder`,
  `expenses.searchPlaceholder`, `users.searchPlaceholder`, `audit.searchPlaceholder` are still used.

### Verification performed

| Check | Result |
|---|---|
| `dotnet build` (ClinicManagement.sln, Debug) | **0 errors, 0 warnings** |
| Grep `_btnSearch` / `btnSearch` / `common.search"` in `/UI` | no match (no Search button left) |
| Live SQL run (read-only harness `%TEMP%\opencode\sortcheck`, local `ClinicDB`, clinic 1021) | **PASSED**: Patients, Appointments, Billing, Prescriptions, Users, Clinics, Expenses and Audit log all return the newest row first; file-number search returns the matching patient; Daily Queue still ascending. |
| Prescriptions picker | typing filters live, list appears under the box, selecting loads the form, Clear and post-save reset the box / list / selection. |

### Assumptions made

1. **Refresh buttons are kept.** They are not redundant: they force a reload that bypasses the debounce and pick up rows changed by other clients. (There is no "More" menu control in the shell, so nothing was moved into one.)
2. **Clinics** have no creation timestamp, so `ClinicID DESC` is used as the "newest first" order. Users use `CreatedDate DESC, UserID DESC`.
3. **Billing** now sorts by `InvoiceDate` (the invoice business date) instead of the daily queue number, so a late-registered older invoice does not jump to the top.
4. **File number = `Patients.PatientID`** (there is no separate column); search matches it through `CONVERT(NVARCHAR(20), p.PatientID)`.
5. **The Prescriptions screen clears the search box, the result list and the selection after a prescription is saved / printed**, so the next patient starts from an empty screen.
6. **Dialogs search without the busy cursor / disabled box** (`SearchPatientsSafeAsync`), otherwise the text box would be disabled on every keystroke.
7. **Medicines stay alphabetical and the Daily Queue stays ascending** - both are ordered lists, not "latest records" lists.
8. **`appsettings.json` still has an empty `Database.Server`**, so the runtime app was not launched; the SQL order was verified with a standalone read-only harness against the local instance instead (harness lives outside the solution and can be deleted).
