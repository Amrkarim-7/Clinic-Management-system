using System;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Financial Reports module (Doctor / SuperAdmin).
    ///
    ///  - the clinic always comes from <see cref="Session.ClinicID"/>,
    ///  - a period is required (both bounds); an inverted range is swapped and a
    ///    range longer than <see cref="MaxRangeDays"/> is refused,
    ///  - revenue = money actually collected (SUM of Invoices.AmountPaid) on
    ///    non-cancelled invoices; expenses = SUM of Expenses.Amount of the same
    ///    period; net income = revenue - expenses,
    ///  - the optional payment-status filter only narrows the invoice side
    ///    (expenses have no payment status and are always included),
    ///  - exporting is protected by <see cref="Permission.ReportsExport"/> and is
    ///    written to the audit log.
    /// </summary>
    public static class ReportBLL
    {
        /// <summary>Maximum length of one report period (about 10 years).</summary>
        public const int MaxRangeDays = 3660;

        /// <summary>
        /// Builds the financial report of the current clinic.
        /// </summary>
        public static async Task<ServiceResult<FinancialReport>> GetAsync(
            DateTime? dateFrom,
            DateTime? dateTo,
            string? status)
        {
            if (!PermissionService.CurrentUserCan(Permission.ReportsView))
                return ServiceResult<FinancialReport>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<FinancialReport>.ErrorKey("reports.noClinic");

            (DateTime from, DateTime to) = NormalizeRange(dateFrom, dateTo);

            if ((to - from).TotalDays > MaxRangeDays)
            {
                return ServiceResult<FinancialReport>.Error(
                    L.T("reports.validation.rangeTooLong", MaxRangeDays));
            }

            string? statusFilter = IsValidStatus(status) ? CanonicalStatus(status!) : null;

            try
            {
                FinancialReport report = await ReportDAL
                    .GetAsync(clinicId, from, to, statusFilter)
                    .ConfigureAwait(false);

                return ServiceResult<FinancialReport>.FromData(report);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not build the financial report.", ex);
                return ServiceResult<FinancialReport>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads the clinic (header of the printed / exported report).</summary>
        public static async Task<ServiceResult<Clinic>> GetClinicAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.ReportsView))
                return ServiceResult<Clinic>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Clinic>.ErrorKey("reports.noClinic");

            try
            {
                Clinic? clinic = await ClinicDAL.GetByIdAsync(clinicId).ConfigureAwait(false);

                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the clinic of the report.", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Checks that the current user may export, then writes the export to the
        /// audit log (best effort).
        /// </summary>
        public static async Task<ServiceResult> LogExportAsync(FinancialReport? report, string? path)
        {
            if (!PermissionService.CurrentUserCan(Permission.ReportsExport))
                return ServiceResult.FailKey("msg.noPermission");

            if (report == null)
                return ServiceResult.FailKey("reports.noData");

            await AuditBLL.LogAsync(
                AuditBLL.ActionReportExported,
                "Financial report " + report.DateFrom.ToString("yyyy-MM-dd") + ".." +
                report.DateTo.ToString("yyyy-MM-dd") + " exported to '" + (path ?? string.Empty) + "'.",
                tableName: "Invoices").ConfigureAwait(false);

            return ServiceResult.Ok();
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>True for Paid / Partial / Unpaid (Cancelled is not a reportable status).</summary>
        public static bool IsValidStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status)) return false;

            foreach (string allowed in InvoiceStatuses.All)
            {
                if (string.Equals(allowed, status.Trim(), StringComparison.OrdinalIgnoreCase) &&
                    !string.Equals(allowed, InvoiceStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }
            }

            return false;
        }

        /// <summary>Canonical spelling of a payment status.</summary>
        public static string CanonicalStatus(string status)
        {
            foreach (string allowed in InvoiceStatuses.All)
            {
                if (string.Equals(allowed, status.Trim(), StringComparison.OrdinalIgnoreCase))
                    return allowed;
            }
            return InvoiceStatuses.Unpaid;
        }

        /// <summary>
        /// Normalizes the period: empty bounds fall back to the current month, an
        /// inverted range is swapped.
        /// </summary>
        public static (DateTime From, DateTime To) NormalizeRange(DateTime? dateFrom, DateTime? dateTo)
        {
            DateTime today = DateTime.Today;

            DateTime from = (dateFrom ?? new DateTime(today.Year, today.Month, 1)).Date;
            DateTime to = (dateTo ?? today).Date;

            return from > to ? (to, from) : (from, to);
        }

        /// <summary>Clinic of the current session (false for a SuperAdmin).</summary>
        private static bool TryGetClinicId(out int clinicId)
        {
            clinicId = Session.ClinicID ?? 0;
            return clinicId > 0;
        }
    }
}
