using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the backup / restore module (SuperAdmin only).
    ///
    /// Rules:
    ///  - <see cref="Permission.BackupRestore"/> is required for the interactive
    ///    backup, folder change and restore,
    ///  - backup files are named <c>ClinicMS_&lt;database&gt;_yyyyMMdd_HHmmss.bak</c>
    ///    and always stored in the configured backup folder (a timestamped file is
    ///    never overwritten),
    ///  - a restore requires an existing .bak file, a second confirmation in the UI
    ///    and is audited,
    ///  - the automatic backup on exit is a configured maintenance task: it uses the
    ///    same folder and is written to the audit log, but it never shows a dialog
    ///    that could block the shutdown.
    ///
    /// The backup file is written by SQL Server, so its folder must be visible to
    /// the SQL Server service account (usually the local machine).
    /// </summary>
    public static class BackupBLL
    {
        /// <summary>Extension of a SQL Server backup file.</summary>
        public const string BackupExtension = ".bak";

        /// <summary>Prefix of every backup file created by the application.</summary>
        public const string FileNamePrefix = "ClinicMS_";

        /// <summary>Last-resort folder when no backup folder is configured.</summary>
        public static string DefaultFolder => Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.MyDocuments),
            "ClinicBackups");

        // ------------------------------------------------------------------
        //  Environment
        // ------------------------------------------------------------------
        /// <summary>Database name taken from the configured connection string.</summary>
        public static string GetDatabaseName()
        {
            try
            {
                var builder = new SqlConnectionStringBuilder(Db.ConnectionString);
                return string.IsNullOrWhiteSpace(builder.InitialCatalog) ? "ClinicDB" : builder.InitialCatalog;
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not read the database name from the connection string: " + ex.Message);
                return "ClinicDB";
            }
        }

        /// <summary>The configured backup folder, or the default folder when none is set.</summary>
        public static string GetBackupFolder()
        {
            string folder = AppConfig.Current.Application.BackupFolder ?? string.Empty;
            return string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder.Trim();
        }

        /// <summary>True when the path is a SQL Server backup file.</summary>
        public static bool IsBackupFile(string? path)
        {
            return !string.IsNullOrWhiteSpace(path) &&
                   path.Trim().EndsWith(BackupExtension, StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Builds a timestamped backup file name inside the folder.</summary>
        public static string BuildBackupFilePath(string folder, DateTime? when = null)
        {
            string safeFolder = string.IsNullOrWhiteSpace(folder) ? DefaultFolder : folder.Trim();
            string stamp = (when ?? DateTime.Now).ToString("yyyyMMdd_HHmmss", CultureInfo.InvariantCulture);
            string fileName = FileNamePrefix + GetDatabaseName() + "_" + stamp + BackupExtension;

            return Path.Combine(safeFolder, fileName);
        }

        /// <summary>Human readable size (KB / MB) of a backup file.</summary>
        public static string FormatSize(long bytes)
        {
            if (bytes <= 0) return "0 KB";
            if (bytes < 1024 * 1024)
                return (bytes / 1024d).ToString("0.0", CultureInfo.CurrentCulture) + " KB";
            if (bytes < 1024L * 1024 * 1024)
                return (bytes / (1024d * 1024)).ToString("0.0", CultureInfo.CurrentCulture) + " MB";

            return (bytes / (1024d * 1024 * 1024)).ToString("0.00", CultureInfo.CurrentCulture) + " GB";
        }

        /// <summary>
        /// Lists the backup files of the folder (newest first). File system work,
        /// always called from a background thread by the screen.
        /// </summary>
        public static Task<List<BackupFileInfo>> GetBackupFilesAsync(string? folder)
        {
            string safeFolder = string.IsNullOrWhiteSpace(folder) ? GetBackupFolder() : folder.Trim();

            return Task.Run(() =>
            {
                var files = new List<BackupFileInfo>();

                try
                {
                    if (!Directory.Exists(safeFolder)) return files;

                    foreach (string path in Directory.EnumerateFiles(safeFolder, "*" + BackupExtension))
                    {
                        try
                        {
                            var info = new FileInfo(path);
                            files.Add(new BackupFileInfo
                            {
                                FullPath = info.FullName,
                                FileName = info.Name,
                                Created = info.CreationTime,
                                SizeBytes = info.Length
                            });
                        }
                        catch (Exception ex)
                        {
                            Logger.Warn("Could not read backup file '" + path + "': " + ex.Message);
                        }
                    }
                }
                catch (Exception ex)
                {
                    Logger.Error("Could not list the backup folder '" + safeFolder + "'.", ex);
                }

                return files
                    .OrderByDescending(file => file.Created)
                    .ThenByDescending(file => file.FileName, StringComparer.OrdinalIgnoreCase)
                    .ToList();
            });
        }

        // ------------------------------------------------------------------
        //  Backup
        // ------------------------------------------------------------------
        /// <summary>
        /// Creates a timestamped backup in the given folder (the configured folder
        /// when null / empty) and returns the full path of the new file.
        /// </summary>
        public static async Task<ServiceResult<string>> CreateBackupAsync(string? folder)
        {
            if (!PermissionService.CurrentUserCan(Permission.BackupRestore))
                return ServiceResult<string>.ErrorKey("msg.noPermission");

            string safeFolder = string.IsNullOrWhiteSpace(folder) ? GetBackupFolder() : folder.Trim();

            if (!EnsureFolder(safeFolder))
                return ServiceResult<string>.ErrorKey("settings.invalidFolder");

            // Remember the folder so the automatic backup uses the same one.
            PersistFolder(safeFolder);

            string filePath = BuildBackupFilePath(safeFolder);

            try
            {
                await BackupDAL.BackupAsync(GetDatabaseName(), filePath).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionBackupCreated,
                    "Database backup created: '" + filePath + "'.",
                    tableName: "Database").ConfigureAwait(false);

                Logger.Info("Database backup created: " + filePath);

                return ServiceResult<string>.FromData(filePath, L.T("backup.success"));
            }
            catch (Exception ex)
            {
                Logger.Error("The database backup failed.", ex);
                return ServiceResult<string>.Error(L.T("backup.failed", ex.Message));
            }
        }

        /// <summary>
        /// Restores the database from a backup file. The UI must confirm the action
        /// before calling this method.
        /// </summary>
        public static async Task<ServiceResult> RestoreAsync(string? filePath)
        {
            if (!PermissionService.CurrentUserCan(Permission.BackupRestore))
                return ServiceResult.FailKey("msg.noPermission");

            if (string.IsNullOrWhiteSpace(filePath) || !File.Exists(filePath))
                return ServiceResult.FailKey("backup.fileMissing");

            if (!IsBackupFile(filePath))
                return ServiceResult.FailKey("backup.invalidFile");

            try
            {
                await BackupDAL.RestoreAsync(GetDatabaseName(), filePath.Trim()).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionDatabaseRestored,
                    "Database restored from '" + filePath.Trim() + "'.",
                    tableName: "Database").ConfigureAwait(false);

                Logger.Info("Database restored from: " + filePath);

                return ServiceResult.Ok(L.T("backup.restoreSuccess"));
            }
            catch (Exception ex)
            {
                Logger.Error("The database restore failed.", ex);
                return ServiceResult.Fail(L.T("backup.restoreFailed", ex.Message));
            }
        }

        /// <summary>
        /// Stores the backup folder in appsettings.json (used by the backup screen).
        /// </summary>
        public static ServiceResult SetBackupFolder(string? folder)
        {
            if (!PermissionService.CurrentUserCan(Permission.BackupRestore))
                return ServiceResult.FailKey("msg.noPermission");

            string safeFolder = (folder ?? string.Empty).Trim();

            if (safeFolder.Length > SettingsBLL.MaxBackupFolderLength)
                return ServiceResult.Fail(L.T("validation.maxLength", SettingsBLL.MaxBackupFolderLength));

            if (safeFolder.Length == 0)
                return ServiceResult.FailKey("backup.noFolder");

            if (!EnsureFolder(safeFolder))
                return ServiceResult.FailKey("settings.invalidFolder");

            PersistFolder(safeFolder);
            return ServiceResult.Ok(L.T("settings.saved"));
        }

        // ------------------------------------------------------------------
        //  Automatic backup on exit
        // ------------------------------------------------------------------
        /// <summary>
        /// Runs the automatic backup configured in the settings.
        /// Called while the shell closes; never throws and never shows a dialog.
        /// Data is the created file path, or an empty string when the backup is
        /// disabled (the caller only logs the result).
        /// </summary>
        public static async Task<ServiceResult<string>> RunAutoBackupOnExitAsync()
        {
            try
            {
                ApplicationSettings settings = AppConfig.Current.Application;

                if (!settings.AutoBackupOnExit)
                    return ServiceResult<string>.FromData(string.Empty);

                string folder = string.IsNullOrWhiteSpace(settings.BackupFolder)
                    ? DefaultFolder
                    : settings.BackupFolder.Trim();

                if (!EnsureFolder(folder))
                    return ServiceResult<string>.ErrorKey("backup.autoBackupSkipped");

                string filePath = BuildBackupFilePath(folder);

                await BackupDAL.BackupAsync(GetDatabaseName(), filePath).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionBackupCreated,
                    "Automatic backup on exit: '" + filePath + "'.",
                    tableName: "Database").ConfigureAwait(false);

                Logger.Info("Automatic backup on exit created: " + filePath);

                return ServiceResult<string>.FromData(filePath, L.T("backup.autoBackupDone", filePath));
            }
            catch (Exception ex)
            {
                Logger.Error("The automatic backup on exit failed.", ex);
                return ServiceResult<string>.Error(L.T("backup.failed", ex.Message));
            }
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Creates the folder when it does not exist (false on failure).</summary>
        private static bool EnsureFolder(string folder)
        {
            try
            {
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Error("The backup folder '" + folder + "' cannot be used.", ex);
                return false;
            }
        }

        /// <summary>Writes the folder into appsettings.json without touching the other settings.</summary>
        private static void PersistFolder(string folder)
        {
            ApplicationSettings settings = SettingsBLL.GetApplicationSettings();
            if (string.Equals(settings.BackupFolder, folder, StringComparison.OrdinalIgnoreCase))
                return;

            settings.BackupFolder = folder;
            AppConfig.ApplyApplicationSettings(settings);
        }
    }
}
