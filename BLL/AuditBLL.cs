using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Thin, fail-safe wrapper around <see cref="AuditLogDAL"/>.
    ///
    /// Auditing must never break a business operation: every exception is
    /// swallowed and written to the log file instead.
    ///
    /// When <paramref name="clinicId"/> / <paramref name="userId"/> are omitted
    /// the values of the current <see cref="Session"/> are used.
    /// </summary>
    public static class AuditBLL
    {
        // Well-known action names (stored in AuditLog.Action).
        public const string ActionLogin = "Login";
        public const string ActionLoginFailed = "LoginFailed";
        public const string ActionLoginLocked = "LoginLocked";
        public const string ActionLogout = "Logout";
        public const string ActionPasswordReset = "PasswordReset";
        public const string ActionFirstRunSetup = "FirstRunSetup";
        public const string ActionUserCreated = "UserCreated";
        public const string ActionUserUpdated = "UserUpdated";
        public const string ActionUserActivated = "UserActivated";
        public const string ActionUserDeactivated = "UserDeactivated";
        public const string ActionUserUnlocked = "UserUnlocked";
        public const string ActionClinicCreated = "ClinicCreated";
        public const string ActionClinicUpdated = "ClinicUpdated";
        public const string ActionClinicActivated = "ClinicActivated";
        public const string ActionClinicDeactivated = "ClinicDeactivated";
        public const string ActionPatientCreated = "PatientCreated";
        public const string ActionPatientUpdated = "PatientUpdated";
        public const string ActionPatientDeleted = "PatientDeleted";
        public const string ActionAppointmentCreated = "AppointmentCreated";
        public const string ActionAppointmentUpdated = "AppointmentUpdated";
        public const string ActionAppointmentStatusChanged = "AppointmentStatusChanged";
        public const string ActionInvoiceCreated = "InvoiceCreated";
        public const string ActionInvoicePaymentCollected = "InvoicePaymentCollected";
        public const string ActionInvoiceCancelled = "InvoiceCancelled";
        public const string ActionPrescriptionCreated = "PrescriptionCreated";
        public const string ActionPrescriptionAllergyWarning = "PrescriptionAllergyWarning";
        public const string ActionPrescriptionAllergyOverride = "PrescriptionAllergyOverride";
        public const string ActionMedicineCreated = "MedicineCreated";
        public const string ActionMedicineUpdated = "MedicineUpdated";
        public const string ActionMedicineDeleted = "MedicineDeleted";
        public const string ActionPatientFileUploaded = "PatientFileUploaded";
        public const string ActionPatientFileDeleted = "PatientFileDeleted";
        public const string ActionPatientFileExported = "PatientFileExported";
        public const string ActionExpenseCreated = "ExpenseCreated";
        public const string ActionExpenseUpdated = "ExpenseUpdated";
        public const string ActionExpenseDeleted = "ExpenseDeleted";
        public const string ActionReportExported = "ReportExported";
        public const string ActionSettingsUpdated = "SettingsUpdated";
        public const string ActionClinicSettingsUpdated = "ClinicSettingsUpdated";
        public const string ActionThemeChanged = "ThemeChanged";
        public const string ActionTimeFormatChanged = "TimeFormatChanged";
        public const string ActionBackupCreated = "BackupCreated";
        public const string ActionDatabaseRestored = "DatabaseRestored";
        public const string ActionRecoveryKeyGenerated = "RecoveryKeyGenerated";
        public const string ActionRecoveryAttemptFailed = "RecoveryAttemptFailed";
        public const string ActionRecoveryAttemptLocked = "RecoveryAttemptLocked";
        public const string ActionRecoverySucceeded = "RecoverySucceeded";

        /// <summary>Rows per page of the audit log viewer.</summary>
        public const int PageSize = 100;

        /// <summary>Maximum length of the search text accepted by the viewer.</summary>
        public const int MaxSearchLength = 150;

        /// <summary>
        /// Writes one audit row. Never throws.
        /// </summary>
        public static async Task LogAsync(
            string action,
            string? details = null,
            string? tableName = null,
            int? recordId = null,
            int? clinicId = null,
            int? userId = null)
        {
            try
            {
                int? effectiveClinicId = clinicId ?? Session.ClinicID;
                int? effectiveUserId = userId ?? Session.CurrentUser?.UserID;

                await AuditLogDAL.InsertAsync(
                    effectiveClinicId,
                    effectiveUserId,
                    action,
                    tableName,
                    recordId,
                    details).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not write the audit entry '" + action + "'.", ex);
            }
        }

        // ------------------------------------------------------------------
        //  Audit log viewer
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads one page of the audit log.
        /// A clinic user only ever sees the entries of his clinic; a SuperAdmin
        /// (ClinicID = NULL) sees the whole log of the installation.
        /// </summary>
        public static async Task<ServiceResult<PagedResult<AuditLogEntry>>> GetPageAsync(
            DateTime? dateFrom,
            DateTime? dateTo,
            string? action,
            string? search,
            int pageNumber)
        {
            if (!PermissionService.CurrentUserCan(Permission.AuditLogView))
                return ServiceResult<PagedResult<AuditLogEntry>>.ErrorKey("msg.noPermission");

            try
            {
                string? term = string.IsNullOrWhiteSpace(search) ? null : search.Trim();
                if (term != null && term.Length > MaxSearchLength)
                    term = term.Substring(0, MaxSearchLength);

                PagedResult<AuditLogEntry> page = await AuditLogDAL.GetPageAsync(
                    Session.ClinicID,
                    NormalizeDate(dateFrom),
                    NormalizeDate(dateTo)?.AddDays(1),   // inclusive end day
                    action,
                    term,
                    pageNumber,
                    PageSize).ConfigureAwait(false);

                return ServiceResult<PagedResult<AuditLogEntry>>.FromData(page);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the audit log.", ex);
                return ServiceResult<PagedResult<AuditLogEntry>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Distinct actions present in the log, for the filter combo.</summary>
        public static async Task<ServiceResult<List<string>>> GetActionsAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.AuditLogView))
                return ServiceResult<List<string>>.ErrorKey("msg.noPermission");

            try
            {
                List<string> actions = await AuditLogDAL.GetActionsAsync(Session.ClinicID).ConfigureAwait(false);
                return ServiceResult<List<string>>.FromData(actions);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the audit actions.", ex);
                return ServiceResult<List<string>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Localized label of a stored action name ("PatientCreated" ->
        /// "Patient created"). Unknown actions are shown as they are stored, so the
        /// viewer never hides information.
        /// </summary>
        public static string GetActionDisplayName(string? action)
        {
            if (string.IsNullOrWhiteSpace(action)) return string.Empty;

            string key = "audit.action." + action.Trim();
            return Localization.HasKey(key) ? L.T(key) : action.Trim();
        }

        /// <summary>Drops the time part of an optional date filter.</summary>
        private static DateTime? NormalizeDate(DateTime? value)
        {
            if (!value.HasValue) return null;
            return value.Value.Date;
        }
    }
}
