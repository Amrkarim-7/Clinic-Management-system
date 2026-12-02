using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Settings screen.
    ///
    /// Two independent parts:
    ///  - the clinic information (name, address, phone, logo) of the session
    ///    clinic, stored in dbo.Clinics,
    ///  - the application preferences (language, printers, A4 / thermal,
    ///    automatic backup folder) stored in appsettings.json.
    ///
    /// Rules:
    ///  - <see cref="Permission.SettingsManage"/> is required for the clinic
    ///    information and the application preferences (printers / backup),
    ///  - the personal preferences (theme, language, time format) only need an
    ///    authenticated session, so a Receptionist can change his own Theme,
    ///    Language and 12h / 24h clock without seeing the clinic settings,
    ///  - the clinic is always <see cref="Session.ClinicID"/>; a SuperAdmin has
    ///    no clinic and can only edit the application preferences,
    ///  - the clinic name stays unique, so it is checked before the update,
    ///  - every saved change is written to the audit log.
    /// </summary>
    public static class SettingsBLL
    {
        /// <summary>Maximum length of Clinics.LogoPath.</summary>
        public const int MaxLogoPathLength = 500;

        /// <summary>Maximum length of a Windows printer name.</summary>
        public const int MaxPrinterNameLength = 200;

        /// <summary>Maximum length of the backup folder path.</summary>
        public const int MaxBackupFolderLength = 500;

        // ------------------------------------------------------------------
        //  Clinic information
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads the clinic of the session. Data is null when the account has no
        /// clinic (SuperAdmin), which is not an error: the screen then only shows
        /// the application preferences.
        /// </summary>
        public static async Task<ServiceResult<Clinic?>> GetClinicAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.SettingsManage))
                return ServiceResult<Clinic?>.ErrorKey("msg.noPermission");

            int? clinicId = Session.ClinicID;
            if (!clinicId.HasValue || clinicId.Value <= 0)
                return ServiceResult<Clinic?>.FromData(null);

            try
            {
                Clinic? clinic = await SettingsDAL.GetClinicAsync(clinicId.Value).ConfigureAwait(false);
                return clinic == null
                    ? ServiceResult<Clinic?>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic?>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the settings of clinic " + clinicId.Value + ".", ex);
                return ServiceResult<Clinic?>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Saves the clinic information of the session clinic.
        /// </summary>
        public static async Task<ServiceResult<Clinic>> SaveClinicAsync(Clinic clinic)
        {
            if (clinic == null) throw new ArgumentNullException(nameof(clinic));

            if (!PermissionService.CurrentUserCan(Permission.SettingsManage))
                return ServiceResult<Clinic>.ErrorKey("msg.noPermission");

            int? clinicId = Session.ClinicID;
            if (!clinicId.HasValue || clinicId.Value <= 0)
                return ServiceResult<Clinic>.ErrorKey("settings.noClinic");

            // The clinic always comes from the session, never from the form.
            clinic.ClinicID = clinicId.Value;

            ServiceResult validation = ValidateClinic(clinic);
            if (!validation.Success)
                return ServiceResult<Clinic>.Error(validation.Message);

            try
            {
                clinic.ClinicName = clinic.ClinicName.Trim();
                clinic.Address = Normalize(clinic.Address);
                clinic.Phone = Normalize(clinic.Phone);
                clinic.LogoPath = Normalize(clinic.LogoPath);

                if (await ClinicDAL.NameExistsAsync(clinic.ClinicName, clinic.ClinicID).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("clinics.validation.nameExists");

                int affected = await SettingsDAL.UpdateClinicInfoAsync(clinic).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionSettingsUpdated,
                    "Clinic information updated: '" + clinic.ClinicName + "'.",
                    tableName: "Clinics",
                    recordId: clinic.ClinicID).ConfigureAwait(false);

                return ServiceResult<Clinic>.FromData(clinic, L.T("settings.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the clinic settings.", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Application preferences
        // ------------------------------------------------------------------
        /// <summary>A copy of the current application preferences (safe to edit).</summary>
        public static ApplicationSettings GetApplicationSettings()
        {
            ApplicationSettings source = AppConfig.Current.Application;
            return new ApplicationSettings
            {
                Language = Localization.NormalizeLanguage(source.Language),
                ReceiptPrinter = source.ReceiptPrinter ?? string.Empty,
                InvoicePrinter = source.InvoicePrinter ?? string.Empty,
                UseA4ForInvoices = source.UseA4ForInvoices,
                AutoBackupOnExit = source.AutoBackupOnExit,
                BackupFolder = source.BackupFolder ?? string.Empty,
                DefaultClinicID = source.DefaultClinicID
            };
        }

        /// <summary>
        /// Saves the application preferences and switches the UI language.
        /// The change is written to appsettings.json and to the audit log.
        /// </summary>
        public static async Task<ServiceResult> SaveApplicationAsync(ApplicationSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            if (!PermissionService.CurrentUserCan(Permission.SettingsManage))
                return ServiceResult.FailKey("msg.noPermission");

            ServiceResult validation = ValidateApplication(settings);
            if (!validation.Success)
                return validation;

            try
            {
                settings.Language = Localization.NormalizeLanguage(settings.Language);
                settings.ReceiptPrinter = (settings.ReceiptPrinter ?? string.Empty).Trim();
                settings.InvoicePrinter = (settings.InvoicePrinter ?? string.Empty).Trim();
                settings.BackupFolder = (settings.BackupFolder ?? string.Empty).Trim();

                // Persist first, then apply: the language switch raises
                // Localization.LanguageChanged and every open screen re-localizes.
                AppConfig.ApplyApplicationSettings(settings);
                Localization.SetLanguage(settings.Language);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionSettingsUpdated,
                    "Application settings updated: language='" + settings.Language +
                    "', invoice printer='" + settings.InvoicePrinter +
                    "', receipt printer='" + settings.ReceiptPrinter +
                    "', auto backup on exit=" + settings.AutoBackupOnExit +
                    ", backup folder='" + settings.BackupFolder + "'.",
                    tableName: "Settings").ConfigureAwait(false);

                return ServiceResult.Ok(L.T("settings.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the application settings.", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  User interface theme (per user)
        // ------------------------------------------------------------------
        /// <summary>
        /// Saves the UI theme of the logged-in user (dbo.Users.ThemeKey) and
        /// applies it immediately to every open form.
        /// A theme is a personal preference, so every authenticated user may
        /// change the theme of his own account.
        /// </summary>
        public static async Task<ServiceResult> SaveThemeAsync(string? themeKey)
        {
            User? user = Session.CurrentUser;
            if (user == null)
                return ServiceResult.FailKey("msg.sessionExpired");

            if (!ThemePresets.IsKnown(themeKey))
                return ServiceResult.FailKey("settings.invalidTheme");

            string key = ThemePresets.NormalizeKey(themeKey);

            try
            {
                int affected = await UserDAL.UpdateThemeKeyAsync(user.UserID, key).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                // Keep the session in sync and refresh the open screens.
                user.ThemeKey = key;
                UiStyle.SetTheme(key);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionThemeChanged,
                    "UI theme changed to '" + key + "'.",
                    tableName: "Users",
                    recordId: user.UserID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("settings.themeSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the UI theme of user " + user.UserID + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Personal preferences (every authenticated user)
        // ------------------------------------------------------------------
        /// <summary>
        /// Saves the UI language of the application and applies it immediately.
        ///
        /// The language is an application-wide preference (appsettings.json), but
        /// every authenticated user, including a Receptionist, may change it.
        /// This is deliberately separate from <see cref="SaveApplicationAsync"/>
        /// so no printer / backup permission is required.
        /// </summary>
        public static async Task<ServiceResult> SaveLanguageAsync(string? language)
        {
            User? user = Session.CurrentUser;
            if (user == null)
                return ServiceResult.FailKey("msg.sessionExpired");

            string normalized = Localization.NormalizeLanguage(language);

            try
            {
                // Persist first, then apply: SetLanguage raises LanguageChanged
                // and every open screen re-localizes without a restart.
                AppConfig.SetLanguage(normalized);
                Localization.SetLanguage(normalized);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionSettingsUpdated,
                    "Language changed to '" + normalized + "' by user '" + user.DisplayName + "'.",
                    tableName: "Settings").ConfigureAwait(false);

                return ServiceResult.Ok(L.T("settings.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the UI language.", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Saves the personal 12h / 24h clock format of the logged-in user
        /// (dbo.Users.TimeFormat) and applies it to every open screen / printout.
        /// A time format is a personal preference, so every authenticated user
        /// may change it.
        /// </summary>
        public static async Task<ServiceResult> SaveTimeFormatAsync(string? timeFormat)
        {
            User? user = Session.CurrentUser;
            if (user == null)
                return ServiceResult.FailKey("msg.sessionExpired");

            if (!UserTimeFormats.IsKnown(timeFormat))
                return ServiceResult.FailKey("settings.invalidTimeFormat");

            string normalized = UserTimeFormats.Normalize(timeFormat);

            try
            {
                int affected = await UserDAL.UpdateTimeFormatAsync(user.UserID, normalized).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                // Keep the session in sync and refresh the open screens.
                user.TimeFormat = normalized;
                Localization.SetTimeFormat(normalized);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionTimeFormatChanged,
                    "Time format changed to '" + normalized + "' by user '" + user.DisplayName + "'.",
                    tableName: "Users",
                    recordId: user.UserID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("settings.timeFormatSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the time format of user " + user.UserID + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation
        // ------------------------------------------------------------------
        /// <summary>Validates the clinic fields (localized messages).</summary>
        public static ServiceResult ValidateClinic(Clinic clinic)
        {
            if (clinic == null) return ServiceResult.FailKey("msg.invalidInput");

            string name = (clinic.ClinicName ?? string.Empty).Trim();
            if (name.Length == 0)
                return ServiceResult.FailKey("clinics.validation.nameRequired");

            if (name.Length > ClinicBLL.MaxNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", ClinicBLL.MaxNameLength));

            if (!string.IsNullOrWhiteSpace(clinic.Address) &&
                clinic.Address.Trim().Length > ClinicBLL.MaxAddressLength)
                return ServiceResult.Fail(L.T("validation.maxLength", ClinicBLL.MaxAddressLength));

            if (!string.IsNullOrWhiteSpace(clinic.Phone) &&
                clinic.Phone.Trim().Length > ClinicBLL.MaxPhoneLength)
                return ServiceResult.Fail(L.T("validation.maxLength", ClinicBLL.MaxPhoneLength));

            if (!string.IsNullOrWhiteSpace(clinic.LogoPath) &&
                clinic.LogoPath.Trim().Length > MaxLogoPathLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxLogoPathLength));

            return ServiceResult.Ok();
        }

        /// <summary>Validates the application preferences (localized messages).</summary>
        public static ServiceResult ValidateApplication(ApplicationSettings settings)
        {
            if (settings == null) return ServiceResult.FailKey("msg.invalidInput");

            string language = Localization.NormalizeLanguage(settings.Language);
            if (language != Localization.Arabic && language != Localization.English)
                return ServiceResult.FailKey("settings.invalidLanguage");

            if (!string.IsNullOrWhiteSpace(settings.InvoicePrinter) &&
                settings.InvoicePrinter.Trim().Length > MaxPrinterNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxPrinterNameLength));

            if (!string.IsNullOrWhiteSpace(settings.ReceiptPrinter) &&
                settings.ReceiptPrinter.Trim().Length > MaxPrinterNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxPrinterNameLength));

            string folder = (settings.BackupFolder ?? string.Empty).Trim();

            if (folder.Length > MaxBackupFolderLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxBackupFolderLength));

            if (settings.AutoBackupOnExit && folder.Length == 0)
                return ServiceResult.FailKey("settings.backupFolderRequired");

            if (folder.Length > 0 && !CanUseFolder(folder))
                return ServiceResult.FailKey("settings.invalidFolder");

            return ServiceResult.Ok();
        }

        /// <summary>
        /// True when the folder exists or can be created. Runs on a background
        /// thread from the UI, so the file system check never blocks the UI.
        /// </summary>
        private static bool CanUseFolder(string folder)
        {
            try
            {
                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);
                return true;
            }
            catch (Exception ex)
            {
                Logger.Warn("Backup folder is not usable: " + ex.Message);
                return false;
            }
        }

        /// <summary>Trims a nullable text field and turns empty strings into NULL.</summary>
        private static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim();
        }
    }
}
