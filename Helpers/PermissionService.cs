using System;
using System.Collections.Generic;
using System.Linq;
using ClinicManagement.Models;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Every action that can be protected by a permission.
    /// </summary>
    public enum Permission
    {
        DashboardView,
        DashboardFinancials,

        PatientsView,
        PatientsCreate,
        PatientsEdit,
        PatientsDelete,

        AppointmentsView,
        AppointmentsManage,

        QueueView,
        QueueCheckIn,

        BillingView,
        BillingCreate,
        BillingCollectPayment,
        BillingCancel,

        /// <summary>May cancel an invoice of any date (Doctor / SuperAdmin).</summary>
        BillingCancelAnyDate,

        PrescriptionsView,
        PrescriptionsManage,

        PatientFilesView,
        PatientFilesManage,

        MedicinesView,
        MedicinesManage,

        ExpensesView,
        ExpensesManage,

        ReportsView,
        ReportsExport,

        ClinicsView,
        ClinicsManage,

        UsersView,
        UsersManage,
        UsersManageReceptionists,

        SettingsManage,

        /// <summary>
        /// May open the Settings screen and change the PERSONAL preferences
        /// (theme, language, time format) of the logged-in account. Granted to
        /// every role, including the Receptionist.
        /// </summary>
        SettingsPersonalView,

        AuditLogView,
        BackupRestore,

        PrintDocuments
    }

    /// <summary>
    /// Modules shown in the side navigation. One module maps to one permission.
    /// </summary>
    public enum AppModule
    {
        Dashboard,
        Patients,
        Appointments,
        DailyQueue,
        Billing,
        Prescriptions,
        PatientFiles,
        Medicines,
        Expenses,
        Reports,
        Clinics,
        Users,
        Settings,
        AuditLog,
        Backup
    }

    /// <summary>
    /// Central permission service. Roles are mapped to permissions in ONE place,
    /// so no screen needs scattered "if (role == ...)" checks.
    ///
    /// Rules from the specification:
    ///  - SuperAdmin : everything (clinics + users + backup).
    ///  - Doctor     : medical records, prescriptions, files, medicines, expenses,
    ///                 financial reports, clinic settings; may manage the
    ///                 receptionists of his own clinic only.
    ///  - Receptionist: registration, appointments, daily queue and basic billing.
    ///                 No prescriptions, no reports, no expenses.
    /// </summary>
    public static class PermissionService
    {
        private static readonly Dictionary<string, HashSet<Permission>> RolePermissions =
            BuildRolePermissions();

        private static readonly (AppModule Module, Permission Permission, string TitleKey)[] ModuleMap =
        {
            (AppModule.Dashboard, Permission.DashboardView, "nav.dashboard"),
            (AppModule.Patients, Permission.PatientsView, "nav.patients"),
            (AppModule.Appointments, Permission.AppointmentsView, "nav.appointments"),
            (AppModule.DailyQueue, Permission.QueueView, "nav.queue"),
            (AppModule.Billing, Permission.BillingView, "nav.billing"),
            (AppModule.Prescriptions, Permission.PrescriptionsView, "nav.prescriptions"),
            (AppModule.Medicines, Permission.MedicinesView, "nav.medicines"),
            (AppModule.Expenses, Permission.ExpensesView, "nav.expenses"),
            (AppModule.Reports, Permission.ReportsView, "nav.reports"),
            (AppModule.Clinics, Permission.ClinicsView, "nav.clinics"),
            (AppModule.Users, Permission.UsersView, "nav.users"),
            (AppModule.Settings, Permission.SettingsPersonalView, "nav.settings"),
            (AppModule.AuditLog, Permission.AuditLogView, "nav.auditLog"),
            (AppModule.Backup, Permission.BackupRestore, "nav.backup")
        };

        /// <summary>
        /// Builds the role → permission map. This is the single source of truth.
        /// </summary>
        private static Dictionary<string, HashSet<Permission>> BuildRolePermissions()
        {
            // SuperAdmin: every permission that exists.
            var superAdmin = new HashSet<Permission>(Enum.GetValues<Permission>());

            var doctor = new HashSet<Permission>
            {
                Permission.DashboardView,
                Permission.DashboardFinancials,
                Permission.PatientsView,
                Permission.PatientsCreate,
                Permission.PatientsEdit,
                Permission.PatientsDelete,
                Permission.AppointmentsView,
                Permission.AppointmentsManage,
                Permission.QueueView,
                Permission.QueueCheckIn,
                Permission.BillingView,
                Permission.BillingCreate,
                Permission.BillingCollectPayment,
                Permission.BillingCancel,
                Permission.BillingCancelAnyDate,
                Permission.PrescriptionsView,
                Permission.PrescriptionsManage,
                Permission.PatientFilesView,
                Permission.PatientFilesManage,
                Permission.MedicinesView,
                Permission.MedicinesManage,
                Permission.ExpensesView,
                Permission.ExpensesManage,
                Permission.ReportsView,
                Permission.ReportsExport,
                Permission.UsersView,
                Permission.UsersManageReceptionists,
                Permission.SettingsManage,
                Permission.SettingsPersonalView,
                Permission.AuditLogView,
                Permission.PrintDocuments
            };

            var receptionist = new HashSet<Permission>
            {
                Permission.DashboardView,
                Permission.PatientsView,
                Permission.PatientsCreate,
                Permission.PatientsEdit,
                Permission.AppointmentsView,
                Permission.AppointmentsManage,
                Permission.QueueView,
                Permission.QueueCheckIn,
                Permission.BillingView,
                Permission.BillingCreate,
                Permission.BillingCollectPayment,
                Permission.BillingCancel,
                Permission.SettingsPersonalView,
                Permission.PrintDocuments
            };

            return new Dictionary<string, HashSet<Permission>>(StringComparer.OrdinalIgnoreCase)
            {
                { UserRoles.SuperAdmin, superAdmin },
                { UserRoles.Doctor, doctor },
                { UserRoles.Receptionist, receptionist }
            };
        }

        /// <summary>Permissions granted to a role.</summary>
        public static IReadOnlyCollection<Permission> GetPermissions(string? role)
        {
            if (!string.IsNullOrEmpty(role) && RolePermissions.TryGetValue(role, out HashSet<Permission>? set))
                return set;
            return Array.Empty<Permission>();
        }

        /// <summary>True when the role has the permission.</summary>
        public static bool HasPermission(string? role, Permission permission)
        {
            return !string.IsNullOrEmpty(role) &&
                   RolePermissions.TryGetValue(role, out HashSet<Permission>? set) &&
                   set.Contains(permission);
        }

        /// <summary>True when the given user has the permission.</summary>
        public static bool Can(User? user, Permission permission)
        {
            return user != null && HasPermission(user.Role, permission);
        }

        /// <summary>True when the logged-in user has the permission.</summary>
        public static bool CurrentUserCan(Permission permission) => Can(Session.CurrentUser, permission);

        /// <summary>Throws <see cref="UnauthorizedAccessException"/> when the permission is missing.</summary>
        public static void Ensure(Permission permission)
        {
            if (!CurrentUserCan(permission))
                throw new UnauthorizedAccessException(L.T("msg.noPermission"));
        }

        /// <summary>Throws <see cref="UnauthorizedAccessException"/> when the module is not allowed.</summary>
        public static void EnsureModule(AppModule module)
        {
            if (!CanAccessModule(Session.Role, module))
                throw new UnauthorizedAccessException(L.T("main.noPermission"));
        }

        /// <summary>Modules the role may open, in navigation order.</summary>
        public static IReadOnlyList<AppModule> GetModules(string? role)
        {
            var modules = new List<AppModule>(ModuleMap.Length);
            foreach ((AppModule module, Permission permission, _) in ModuleMap)
            {
                if (HasPermission(role, permission))
                    modules.Add(module);
            }
            return modules;
        }

        /// <summary>Modules the logged-in user may open.</summary>
        public static IReadOnlyList<AppModule> GetCurrentUserModules() => GetModules(Session.Role);

        /// <summary>True when the role may open the module.</summary>
        public static bool CanAccessModule(string? role, AppModule module)
        {
            foreach ((AppModule mappedModule, Permission permission, _) in ModuleMap)
            {
                if (mappedModule == module)
                    return HasPermission(role, permission);
            }
            return false;
        }

        /// <summary>Localization key of the module title (used by the side navigation).</summary>
        public static string GetModuleTitleKey(AppModule module)
        {
            foreach ((AppModule mappedModule, _, string titleKey) in ModuleMap)
            {
                if (mappedModule == module)
                    return titleKey;
            }
            return "nav.mainMenu";
        }

        /// <summary>
        /// Extra business rule on top of the permissions: who may edit whom.
        /// SuperAdmin manages every user; a Doctor only manages Receptionists
        /// that belong to his own clinic.
        /// </summary>
        public static bool CanManageUser(User? currentUser, User? targetUser)
        {
            if (currentUser == null || targetUser == null) return false;
            if (!Can(currentUser, Permission.UsersView)) return false;

            if (currentUser.IsSuperAdmin)
                return true;

            if (currentUser.IsDoctor)
            {
                return targetUser.IsReceptionist &&
                       currentUser.ClinicID.HasValue &&
                       targetUser.ClinicID.HasValue &&
                       currentUser.ClinicID.Value == targetUser.ClinicID.Value;
            }

            return false;
        }

        /// <summary>True when the current user may manage the target user.</summary>
        public static bool CurrentUserCanManageUser(User? targetUser) => CanManageUser(Session.CurrentUser, targetUser);
    }
}
