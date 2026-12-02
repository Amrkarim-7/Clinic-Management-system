using System;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Dashboard (the first screen of the shell).
    ///
    ///  - requires <see cref="Permission.DashboardView"/> (every role has it),
    ///  - the clinic always comes from <see cref="Session.ClinicID"/>; a
    ///    SuperAdmin (ClinicID NULL) has no clinic, so the UI shows a localized
    ///    "select / no clinic" state instead of KPIs,
    ///  - the operational KPIs come from dbo.usp_Dashboard,
    ///  - the financial figures (today's revenue, outstanding balance and the
    ///    month-to-date net income) are only filled when the user has
    ///    <see cref="Permission.DashboardFinancials"/> (Doctor / SuperAdmin).
    ///    For every other role the DAL values are discarded, so the financial
    ///    numbers never reach the Receptionist screen,
    ///  - the dashboard is read-only: no audit entry is written on a refresh.
    /// </summary>
    public static class DashboardBLL
    {
        /// <summary>
        /// Loads one snapshot of the current clinic. Financial values are zeroed
        /// (and <see cref="DashboardSnapshot.IncludesFinancials"/> is false) when
        /// the user may not see them.
        /// </summary>
        public static async Task<ServiceResult<DashboardSnapshot>> GetAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.DashboardView))
                return ServiceResult<DashboardSnapshot>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<DashboardSnapshot>.ErrorKey("dashboard.noClinic");

            bool includesFinancials = PermissionService.CurrentUserCan(Permission.DashboardFinancials);

            try
            {
                DashboardSnapshot snapshot = await DashboardDAL
                    .GetAsync(clinicId)
                    .ConfigureAwait(false);

                if (snapshot == null)
                    return ServiceResult<DashboardSnapshot>.ErrorKey("msg.dataLoadFailed");

                snapshot.IncludesFinancials = includesFinancials;

                if (!includesFinancials)
                {
                    // Never leak financial numbers to a role that may not see them.
                    snapshot.TodayRevenue = 0m;
                    snapshot.OutstandingAmount = 0m;
                    snapshot.MonthRevenue = 0m;
                    snapshot.MonthExpenses = 0m;
                }

                return ServiceResult<DashboardSnapshot>.FromData(snapshot);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the dashboard.", ex);
                return ServiceResult<DashboardSnapshot>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>True when the current user may see the financial KPI cards.</summary>
        public static bool CanSeeFinancials() =>
            PermissionService.CurrentUserCan(Permission.DashboardFinancials);

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Clinic of the current session (false for a SuperAdmin).</summary>
        private static bool TryGetClinicId(out int clinicId)
        {
            clinicId = Session.ClinicID ?? 0;
            return clinicId > 0;
        }
    }
}
