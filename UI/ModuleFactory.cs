using System;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Creates the screen (UserControl) of a navigation module.
    ///
    /// Modules implemented so far:
    ///  - Patients (Phase 4),
    ///  - Appointments + Daily Queue (Phase 5),
    ///  - Clinics (SuperAdmin only, Phase 3),
    ///  - Users   (SuperAdmin / Doctor, Phase 3).
    ///
    /// Every other module gets a localized placeholder so the navigation is
    /// already fully usable; the real screens replace the placeholders in the
    /// next phases.
    /// </summary>
    public static class ModuleFactory
    {
        /// <summary>Builds a new screen instance for the module.</summary>
        public static Control Create(AppModule module)
        {
            switch (module)
            {
                case AppModule.Dashboard:
                    return new DashboardControl();

                case AppModule.Patients:
                    return new PatientsControl();

                case AppModule.Appointments:
                    return new AppointmentsControl();

                case AppModule.DailyQueue:
                    return new DailyQueueControl();

                case AppModule.Billing:
                    return new BillingControl();

                case AppModule.Prescriptions:
                    return new PrescriptionsControl();

                case AppModule.Medicines:
                    return new MedicinesControl();

                case AppModule.PatientFiles:
                    return new PatientFilesControl();

                case AppModule.Expenses:
                    return new ExpensesControl();

                case AppModule.Reports:
                    return new ReportsControl();

                case AppModule.Clinics:
                    return new ClinicsControl();

                case AppModule.Users:
                    return new UsersControl();

                case AppModule.Settings:
                    return new SettingsControl();

                case AppModule.AuditLog:
                    return new AuditLogControl();

                case AppModule.Backup:
                    return new BackupControl();

                default:
                    return new PlaceholderControl(
                        PermissionService.GetModuleTitleKey(module),
                        "main.moduleUnavailable");
            }
        }
    }
}
