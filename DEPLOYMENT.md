# Clinic Management System — Deployment Guide

This document explains how to install the desktop application and its SQL Server
database on a real clinic network: one central database, one copy of the
application per computer, any number of clinics in the same database.

---

## 1. What gets deployed

| Part | What it is | Where it goes |
|------|------------|---------------|
| `ClinicManagement.exe` (+ `*.dll`, `*.json`) | The WinForms desktop application (.NET 8) | Every client PC |
| `Database\01_CreateDatabase.sql` | Creates the database, tables, indexes, stored procedures and the seed data | Run once on the SQL Server |
| `appsettings.json` | Per-PC configuration (connection, language, printers, backup folder) | Next to the `.exe` on every PC |
| Backup folder | SQL Server `.bak` files | A folder **on the SQL Server machine** (or a UNC share the server can write to) |
| `Logs\` | Daily log files | Created automatically next to the `.exe` |

The application is a **Windows desktop** program. There is no web server and no
browser is involved.

---

## 2. Requirements

### SQL Server (one machine, the "server")

* SQL Server 2019 or newer (Express is enough for a single clinic; Standard for
  many clinics / larger databases).
* TCP/IP enabled and port **1433** open in Windows Firewall (only needed when the
  clients are on other PCs).
* A login for the application. Either:
  * **SQL Server authentication** (recommended for workgroups), or
  * **Windows authentication** (recommended inside an Active Directory domain).

### Client PCs (reception / doctor rooms)

* Windows 10 or Windows 11, 64-bit.
* .NET 8 **Desktop Runtime** (x64) — **not** needed when you publish
  self-contained (see §5).
* Screen resolution 1366×768 or higher.
* Network access to the SQL Server on port 1433.

### Printers

* An A4 printer for invoices and reports.
* An 80 mm thermal printer for receipts and prescriptions (optional but
  supported). Installed as normal Windows printers on the client PC.

---

## 3. Create the database (once)

1. Copy `Database\01_CreateDatabase.sql` to the SQL Server machine.
2. Run it with SQL Server Management Studio (open the script → **Execute**) or
   with `sqlcmd`:

   ```bat
   sqlcmd -S localhost -E -i "C:\Deploy\Database\01_CreateDatabase.sql"
   ```

   Use `-U <login> -P <password>` instead of `-E` for SQL authentication.

3. The script is **idempotent**: it only creates what is missing and prints what
   it did. It creates:
   * the database `ClinicDB` (change the name in the script first if you prefer
     another name — then use the same name in `appsettings.json`),
   * all tables (`Clinics`, `Users`, `Patients`, `Appointments`, `Prescriptions`,
     `PrescriptionItems`, `PatientFiles`, `Invoices`, `Expenses`,
     `EgyptianMedicines`, `DailyQueueCounter`, `AuditLog`),
   * the indexes and the stored procedures (`usp_CreateInvoice`,
     `usp_Dashboard`),
   * a seed clinic and the `superadmin` user with a **placeholder** password.

4. The `superadmin` account cannot log in until the first-run setup sets a real
   password (see §8). Its username is **`superadmin`** and it has
   `ClinicID = NULL`, i.e. it can see every clinic.

### Application login (least privilege)

Create a dedicated login instead of using `sa`:

```sql
USE master;
CREATE LOGIN ClinicApp WITH PASSWORD = N'Change_me_2026!', CHECK_POLICY = ON;

USE ClinicDB;
CREATE USER ClinicApp FOR LOGIN ClinicApp;
ALTER ROLE db_datareader ADD MEMBER ClinicApp;
ALTER ROLE db_datawriter ADD MEMBER ClinicApp;
GRANT EXECUTE TO ClinicApp;
```

Backup and restore need extra rights on the database server:

```sql
ALTER ROLE db_backupoperator ADD MEMBER ClinicApp;   -- BACKUP DATABASE
GRANT ALTER ANY DATABASE TO ClinicApp;               -- SET SINGLE_USER / MULTI_USER
GRANT CREATE ANY DATABASE TO ClinicApp;              -- RESTORE ... WITH REPLACE
```

> `RESTORE` needs to read the backup file and write the database files, therefore
> the account used by the application (and the SQL Server service account) must be
> able to access the backup folder — see §10.

If the clinic does not want a SQL login, use Windows authentication instead and
grant the same rights to the domain group of the users.

---

## 4. Build and publish the application

On the development machine:

```bat
cd "D:\Clinic management system"

:: Self-contained, single folder, no .NET installation on the clients
dotnet publish ClinicManagement.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true ^
    -o "D:\Deploy\ClinicMS"
```

Alternative (smaller download, requires the .NET 8 Desktop Runtime on every PC):

```bat
dotnet publish ClinicManagement.csproj -c Release -r win-x64 --self-contained false ^
    -o "D:\Deploy\ClinicMS"
```

The publish folder contains:

```
ClinicMS\
    ClinicManagement.exe
    appsettings.json          <- edit per PC
    *.dll                     <- Microsoft.Data.SqlClient, ClosedXML, ...
    Database\                 <- copy it manually from the source tree
```

`appsettings.json` is copied next to the executable automatically by the project
file; the `Database` scripts are **not** embedded in the executable, so copy the
folder as well (it is only needed for the initial installation).

---

## 5. Install on each client PC

1. Create a folder that normal users can write to, for example `C:\ClinicMS`
   (avoid `C:\Program Files` unless you plan to run the application elevated —
   the program writes `appsettings.json` and the `Logs` folder next to itself).
2. Copy the publish folder there.
3. Edit `appsettings.json` for that PC (see §6).
4. Create a desktop shortcut to `ClinicManagement.exe`.
5. Start the application. On the first start without a connection string the
   **Connection Settings** window appears.

Recommended layout on a client:

```
C:\ClinicMS\
    ClinicManagement.exe
    appsettings.json
    Logs\2026-11-15.log        (created automatically)
```

---

## 6. `appsettings.json` reference

The file lives next to `ClinicManagement.exe` and is written by the application
when the user changes the language, the printers or the backup folder, so the
account running the program needs **modify** rights on that file.

```json
{
  "ConnectionString": "",
  "Database": {
    "Server": "SQLSERVER01\\SQLEXPRESS",
    "Database": "ClinicDB",
    "IntegratedSecurity": false,
    "UserName": "ClinicApp",
    "Password": "Change_me_2026!",
    "Encrypt": true,
    "TrustServerCertificate": true,
    "ConnectTimeout": 15
  },
  "Application": {
    "Language": "ar",
    "ReceiptPrinter": "",
    "InvoicePrinter": "",
    "UseA4ForInvoices": true,
    "AutoBackupOnExit": true,
    "BackupFolder": "D:\\ClinicBackups"
  }
}
```

| Field | Meaning |
|-------|---------|
| `ConnectionString` | Optional full connection string. When set it **wins** over the `Database` block; leave it empty to use the fields below. |
| `Database.Server` | SQL Server instance, e.g. `localhost`, `192.168.1.10`, `SQLSERVER01\SQLEXPRESS`. |
| `Database.Database` | Database name created in §3 (`ClinicDB` by default). |
| `Database.IntegratedSecurity` | `true` = Windows authentication (domain), `false` = SQL login. |
| `Database.UserName` / `Password` | SQL login, ignored when `IntegratedSecurity` is `true`. |
| `Database.Encrypt` | Encrypt the connection (keep `true`). |
| `Database.TrustServerCertificate` | `true` accepts the server's self-signed certificate (typical for a local SQL Server). |
| `Database.ConnectTimeout` | Seconds to wait for the server (15 is a good default). |
| `Application.Language` | `"ar"` (Arabic, RTL) or `"en"` (English, LTR). Can be switched at runtime. |
| `Application.InvoicePrinter` | A4 printer name; empty = Windows default. |
| `Application.ReceiptPrinter` | 80 mm receipt printer name; empty = Windows default. |
| `Application.UseA4ForInvoices` | Default paper for invoices (`true` = A4, `false` = 80 mm). |
| `Application.AutoBackupOnExit` | Create a backup automatically when the last window closes. |
| `Application.BackupFolder` | **Path on the SQL Server machine** (see §10). Empty = `Backups` folder next to the executable, which fails for a remote server. |

The same values can be entered through the in-app **Connection Settings** window
(first start or when the connection test fails).

---

## 7. Multi-PC and multi-clinic setup

1. Install the application on every PC with the **same** `Database.Server` and
   `Database.Database`; each PC may use a different printer and language.
2. Sign in as `superadmin` on one PC.
3. Create the clinics (`Clinics` screen → Add).
4. Create the users (`Users` screen):
   * one **Doctor** per clinic,
   * **Receptionist** accounts for the front desk,
   * a SuperAdmin has no clinic and is not tied to any branch.
5. Sign out and let each user sign in on his own PC. Every clinical query is
   scoped by the clinic of the signed-in user; a clinic can never see another
   clinic's patients, invoices, prescriptions or expenses.

Network checklist:

* SQL Server Browser service running when using a named instance
  (`SERVER\SQLEXPRESS`).
* TCP/IP protocol enabled in SQL Server Configuration Manager.
* Windows Firewall inbound rule for TCP 1433 (and UDP 1434 for the Browser).
* SQL Server authentication mode = "SQL Server and Windows Authentication mode"
  when using a SQL login.

---

## 8. First start and SuperAdmin setup

1. Start the application → **Connection Settings** (only when no connection is
   configured). Enter the server, database and credentials, press **Test**, then
   **Save**.
2. Because the seeded `superadmin` still has the placeholder password, the
   **first-run setup** window appears. Enter and confirm a strong password
   (minimum length enforced by the application).
3. Sign in as `superadmin`, create the clinics and their users, then hand the
   accounts to the staff.
4. From now on the application opens the login window; after a logout it returns
   to the login window without restarting.

> Keep the SuperAdmin password in a safe place: it is the only account that can
> manage clinics, users, backups and restores.

---

## 9. Language, printers and backup settings

* **Language** — Arabic is the default. Switch with the button in the header; the
  whole UI mirrors (side navigation to the right, RTL text) without a restart.
  The choice is stored in `appsettings.json` and is applied to the next start too.
* **Printers** — choose the A4 and receipt printers in **Settings**; empty means
  "Windows default printer". Printers are read from the Windows print queue.
* **Backup folder and automatic backup** — see §10.

---

## 10. Backups and restore

### Where do the files go?

SQL Server writes the `.bak` file itself, so the path must be **valid on the SQL
Server machine**, not on the client:

* good: `D:\ClinicBackups`, `\\SERVER01\Backups\Clinic`
* bad: `C:\Users\Reception\Documents` (a path that only exists on the client)

The SQL Server service account (`NT SERVICE\MSSQLSERVER` for the default
instance, `NT SERVICE\MSSQL$SQLEXPRESS` for Express) must be able to write to the
folder. Example (run as administrator on the server):

```bat
mkdir D:\ClinicBackups
icacls "D:\ClinicBackups" /grant "NT SERVICE\MSSQLSERVER:(OI)(CI)M"
```

For a named instance use `NT SERVICE\MSSQL$SQLEXPRESS` instead.

### Manual backup

Sign in as SuperAdmin → **Backup & Restore** → choose the folder → **Backup Now**.
The file is named `ClinicMS_<database>_yyyyMMdd_HHmmss.bak`. Every backup is
written to the audit log (`BackupCreated`).

### Automatic backup on exit

Enable **Automatic backup on exit** in **Settings** and choose the folder. When a
user closes the main window (not a logout, not a Windows shutdown) the
application shows a small progress window and creates a timestamped backup before
exiting. If the folder is not writable the backup is skipped and the reason is
logged; the application still closes.

The automatic backup is a maintenance task of the installation and runs for the
configured folder regardless of the role of the user who closes the window.

### Restore (destructive — SuperAdmin only)

1. Ask **every** user on every PC to close the application.
2. Sign in as SuperAdmin on one PC → **Backup & Restore**.
3. Select a `.bak` file in the list (refresh if needed) → **Restore**.
4. Read the warning, tick **"I understand the current data will be replaced"**
   and confirm the second dialog.
5. The application switches the database to single-user mode, restores it with
   `REPLACE, RECOVERY`, returns it to multi-user mode and then closes itself.
   Start it again — the restored data is now live.

Manual restore (if the application cannot start): run the same steps in SSMS:

```sql
ALTER DATABASE ClinicDB SET SINGLE_USER WITH ROLLBACK IMMEDIATE;
RESTORE DATABASE ClinicDB FROM DISK = N'D:\ClinicBackups\ClinicMS_ClinicDB_20261115_200000.bak'
    WITH REPLACE, RECOVERY;
ALTER DATABASE ClinicDB SET MULTI_USER;
```

Copy backups to another disk or a network share regularly — a backup stored on
the same disk as the database does not protect against disk failure.

---

## 11. Logs and diagnostics

* Every day gets a log file: `<application folder>\Logs\yyyy-MM-dd.log`.
* Errors (including unhandled UI exceptions), logins, permission refusals, audit
  events and backup results are written there.
* When the user sees an error message, it contains the path of today's log file;
  send that file to support. The message itself never contains a stack trace.
* The audit log is visible in the application (SuperAdmin / Doctor, filtered by
  clinic and date) and is stored in the `AuditLog` table.

---

## 12. Updating the application

1. Publish the new version (§4).
2. On each PC, close the application.
3. Replace the `.exe` and `.dll` files in the installation folder.
4. **Keep** `appsettings.json` (connection, language, printers, backup folder).
5. Start the application and check the login.

Database changes (if a future version needs them) ship as a script in
`Database\`; run it before starting the new version.

---

## 13. Security checklist

* [ ] `superadmin` password changed from the placeholder (first-run setup done).
* [ ] A dedicated SQL login is used instead of `sa`.
* [ ] Passwords are stored as PBKDF2-SHA256 hashes (150 000 iterations, random
      salt) — never in plain text; nobody can read them from the database.
* [ ] Lockout: 5 wrong passwords lock the account for 5 minutes.
* [ ] Roles: SuperAdmin manages clinics/users/backups, Doctor has the medical and
      financial screens, Receptionist only registration, appointments, queue and
      basic billing.
* [ ] Each clinic only sees its own data (enforced in the DAL/BLL, not only in
      the UI).
* [ ] The backup folder is writable **only** by the SQL Server service account
      and the administrators.
* [ ] Backups are copied off the server regularly.
* [ ] The SQL Server is not exposed to the internet (port 1433 stays on the LAN).
* [ ] Log files are rotated/archived as required by the clinic's policy.

---

## 14. Troubleshooting

| Symptom | Likely cause | Fix |
|---------|--------------|-----|
| "Cannot connect to the server" at startup | Wrong server name, SQL not running, firewall | Test with SSMS from the same PC; check TCP/IP + port 1433; use `SERVER\INSTANCE`. |
| Login fails for a correct password | Account locked (5 attempts), clinic deactivated, or placeholder password | Wait 5 minutes / unlock in **Users**, activate the clinic, or run the first-run setup. |
| "This account is not attached to a clinic" | SuperAdmin opened a clinical screen | Use a clinic account (Doctor); SuperAdmin manages clinics/users. |
| Backup fails with "access denied" / "cannot open backup device" | Folder does not exist on the server or the service account cannot write to it | Create the folder **on the server**, grant modify to `NT SERVICE\MSSQLSERVER` (or `NT SERVICE\MSSQL$SQLEXPRESS`). |
| Restore fails with "database in use" | Another client is still connected | Close the application on every PC, then retry. |
| Barcode/Arabic text shows as `?` in old log viewers | Console/editor encoding, not the application | Open the log file with UTF-8 (Notepad, VS Code). The UI itself is fully Unicode. |
| Prints go to the wrong printer | Printer not installed on that PC or default changed | Choose the printer explicitly in **Settings**; empty = Windows default. |
| Excel export fails | Target file open in Excel or folder read-only | Close the file / choose another folder. |
| Application closes after a restore | Expected behaviour | Start it again; the restored database is now used. |
| Need to see what happened | Logs | `<app folder>\Logs\yyyy-MM-dd.log` and the in-app audit log. |

---

## 15. Quick reference

```bat
:: Create the database
sqlcmd -S localhost -E -i "C:\Deploy\Database\01_CreateDatabase.sql"

:: Publish self-contained
dotnet publish ClinicManagement.csproj -c Release -r win-x64 --self-contained true ^
    -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o "D:\Deploy\ClinicMS"

:: Verify the database exists
sqlcmd -S localhost -E -Q "SELECT name FROM sys.databases WHERE name = 'ClinicDB'"
```

Default seed account: `superadmin` (no clinic) — password set on first run.
Default language: Arabic (`ar`); switchable to English (`en`) at runtime.
