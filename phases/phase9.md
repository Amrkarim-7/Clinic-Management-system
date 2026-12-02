PHASE 9: Final features and review.

1. Settings screen: clinic info (name, address, phone, logo), default language, printer preferences.
2. Backup/Restore: BACKUP DATABASE to a chosen folder with timestamped file name, and RESTORE with confirmation (SuperAdmin only). Optional auto-backup on app close.
3. Audit log viewer (SuperAdmin/Doctor) with filters.
4. Global error handler (Application.ThreadException + UnhandledException) that logs and shows a localized message.
5. Final REVIEW of the whole project: use grep to find (a) any SQL without ClinicID filter on clinical tables, (b) any non-parameterized query, (c) UI texts not using L.T(), (d) missing RTL handling, (e) blocking calls on the UI thread. Fix every problem.
6. Write /DEPLOYMENT.md: publishing the app, installing on multiple PCs, SQL Server connection setup.
Run dotnet build, fix errors, update PROGRESS.md.
