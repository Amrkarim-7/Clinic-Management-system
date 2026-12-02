Act as a Senior C# WinForms and SQL Server developer.

PROJECT: "Clinic Management System" - a Windows DESKTOP application (NOT web).

STACK (strict):
- C# on .NET 8, Windows Forms. SQL Server only.
- Raw ADO.NET only (Microsoft.Data.SqlClient: SqlConnection, SqlCommand, SqlDataAdapter). NO Entity Framework, NO Dapper, NO web frameworks.
- Only allowed NuGet packages: Microsoft.Data.SqlClient, ClosedXML (Excel export). Nothing else.

ARCHITECTURE (3 layers in one solution, folders: /UI, /BLL, /DAL, /Models, /Helpers, /Resources, /Database):
- DAL: all SQL lives here. Every query is PARAMETERIZED (never string concatenation). Every query on clinical tables MUST filter by ClinicID taken from Session.ClinicID.
- BLL: validation and business rules, calls DAL.
- UI: UserControls loaded into a Panel (panelContainer, Dock=Fill) inside MainForm. No SQL in UI code.
- Database operations run with async/await so the UI never freezes. All exceptions are caught and logged to a log file; the user sees a friendly localized message.

MULTI-LANGUAGE: Arabic (RTL) and English (LTR), switchable at runtime without restarting. Use a custom dictionary-based Localization helper (L.T("key")) with Arabic and English dictionaries. Every UI text must come from it. On switching language, set RightToLeft and RightToLeftLayout and refresh all open controls.

MULTI-CLINIC: one central database, many clinics. Every clinical table has ClinicID. Users belong to one clinic. A SuperAdmin (ClinicID NULL) manages clinics and users.

ROLES: SuperAdmin, Doctor, Receptionist.
- Doctor: patient medical records, prescriptions, financial reports, expenses, clinic settings.
- Receptionist: patient registration, appointments, daily queue, basic billing only. Cannot see prescription content, reports, or expenses.
- Permissions are enforced through a central PermissionService, not scattered ifs.

SECURITY: passwords hashed with PBKDF2 (Rfc2898DeriveBytes, SHA256, 100000+ iterations, random salt per user). Never MD5/SHA1. Account lockout after 5 failed logins for 5 minutes.

UI STYLE: modern flat design, Maroon #800000 and White. Side navigation (left in English, right in Arabic). DataGridView: maroon header with white text, light-gray grid lines, alternating row color, ReadOnly, AllowUserToResizeRows=false, full-row selection.

DATABASE TABLES (names are fixed): Clinics, Users, Patients, Appointments, Prescriptions, PrescriptionItems, PatientFiles, Invoices, Expenses, EgyptianMedicines, DailyQueueCounter, AuditLog.

WORKING RULES (agent mode):
- Create real files in the project folder; never print whole files in chat.
- After finishing any phase: run `dotnet build`, fix ALL errors, then stop.
- Update PROGRESS.md at the end of every phase: files created, classes, public method signatures, localization keys added, assumptions made.
- Read PROGRESS.md at the start of every session before writing code.
- Never rename existing classes/methods unless asked.
- Never ask me questions; make reasonable assumptions and record them in PROGRESS.md.
- Give COMPLETE files, never "rest of code same" or "..." placeholders.
- Comment code clearly (English comments).
- Database scripts go in /Database/*.sql. If SQL Server is reachable, run them with sqlcmd and verify.
