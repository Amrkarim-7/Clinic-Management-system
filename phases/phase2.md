PHASE 2: Solution foundation. The database from Phase 1 already exists.

Create complete code for:
1. Project structure and the .csproj (net8.0-windows, UseWindowsForms).
2. appsettings.json connection string handling, with a first-run "Connection Settings" form to enter server/database and test the connection.
3. /DAL/Db.cs: helper with ExecuteNonQueryAsync, ExecuteScalarAsync, GetDataTableAsync, ExecuteReaderAsync, and transaction support. All take SqlParameter[].
4. /Helpers/Session.cs (CurrentUser, ClinicID, Role, Language), /Helpers/PasswordHasher.cs (PBKDF2), /Helpers/Logger.cs (file log in /Logs, daily file), /Helpers/PermissionService.cs (role to allowed modules/actions).
5. /Helpers/Localization.cs: L.T("key"), SetLanguage("ar"/"en"), event LanguageChanged, and a method ApplyRtl(Control) that recursively sets RightToLeft/RightToLeftLayout. Include starter dictionaries with ALL keys needed for the whole app (navigation, buttons, column headers, messages) in Arabic and English, at least 150 keys.
6. /Helpers/UiStyle.cs: colors (Maroon #800000, etc.), StyleGrid(DataGridView), StylePrimaryButton(Button), StyleTextBox.
7. /UI/BaseUserControl.cs: base class for all screens, subscribes to LanguageChanged and calls an overridable ApplyLanguage().
8. Models: User, Patient, Appointment, Invoice, Prescription, PrescriptionItem, PatientFile, Expense, Medicine, Clinic.
Run dotnet build, fix errors, update PROGRESS.md.
