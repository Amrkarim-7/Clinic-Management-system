using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules for the users administration screen.
    ///
    /// Rules:
    ///  - the SuperAdmin manages every account and every clinic,
    ///  - a Doctor only manages Receptionists of his own clinic
    ///    (enforced here AND by <see cref="PermissionService.CanManageUser"/>),
    ///  - a user can never deactivate his own account,
    ///  - the last active SuperAdmin can never be demoted or deactivated,
    ///  - passwords are always stored as PBKDF2 (hash + salt),
    ///  - every change is written to the audit log.
    /// </summary>
    public static class UserBLL
    {
        /// <summary>Maximum length of Users.Username.</summary>
        public const int MaxUsernameLength = 50;

        /// <summary>Maximum length of Users.FullName.</summary>
        public const int MaxFullNameLength = 150;

        /// <summary>Minimum length of a username.</summary>
        public const int MinUsernameLength = 3;

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads the users the current user may see.
        /// A Doctor always sees only the Receptionists of his own clinic.
        /// </summary>
        public static async Task<ServiceResult<List<User>>> GetAllAsync(
            int? clinicId,
            string? role,
            string? search)
        {
            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult<List<User>>.ErrorKey("msg.noPermission");

            // A Doctor may only look at his own clinic's receptionists.
            if (!current.IsSuperAdmin)
            {
                clinicId = current.ClinicID;
                role = UserRoles.Receptionist;
            }

            try
            {
                List<User> users = await UserDAL.GetAllAsync(clinicId, role, search).ConfigureAwait(false);
                return ServiceResult<List<User>>.FromData(users);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the users.", ex);
                return ServiceResult<List<User>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one user (the caller must be allowed to manage it).</summary>
        public static async Task<ServiceResult<User>> GetByIdAsync(int userId)
        {
            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult<User>.ErrorKey("msg.noPermission");

            try
            {
                User? user = await UserDAL.GetByIdAsync(userId).ConfigureAwait(false);
                if (user == null)
                    return ServiceResult<User>.ErrorKey("msg.notFound");

                if (!PermissionService.CanManageUser(current, user))
                    return ServiceResult<User>.ErrorKey("users.cannotManage");

                return ServiceResult<User>.FromData(user);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load user " + userId + ".", ex);
                return ServiceResult<User>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Clinics that may be assigned to a user: all active clinics for the
        /// SuperAdmin, only the own clinic for a Doctor.
        /// </summary>
        public static async Task<ServiceResult<List<Clinic>>> GetAssignableClinicsAsync()
        {
            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult<List<Clinic>>.ErrorKey("msg.noPermission");

            try
            {
                List<Clinic> clinics = current.IsSuperAdmin
                    ? await ClinicDAL.GetAllAsync(includeInactive: false).ConfigureAwait(false)
                    : await ClinicDAL.GetAllAsync(includeInactive: true).ConfigureAwait(false);

                if (!current.IsSuperAdmin)
                {
                    clinics = clinics.FindAll(c => c.ClinicID == (current.ClinicID ?? 0));
                }

                return ServiceResult<List<Clinic>>.FromData(clinics);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the clinics for the user editor.", ex);
                return ServiceResult<List<Clinic>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Roles the current user may assign.</summary>
        public static IReadOnlyList<string> GetAssignableRoles()
        {
            User? current = Session.CurrentUser;
            if (current == null) return Array.Empty<string>();

            if (current.IsSuperAdmin)
                return UserRoles.All;

            if (current.IsDoctor)
                return new[] { UserRoles.Receptionist };

            return Array.Empty<string>();
        }

        // ------------------------------------------------------------------
        //  Create / update
        // ------------------------------------------------------------------
        /// <summary>Creates a new account with a PBKDF2 password.</summary>
        public static async Task<ServiceResult<User>> CreateAsync(
            User user,
            string? password,
            string? confirmPassword)
        {
            if (user == null) throw new ArgumentNullException(nameof(user));

            User? current = Session.CurrentUser;
            if (current == null || !CanCreateUsers(current))
                return ServiceResult<User>.ErrorKey("msg.noPermission");

            // A Doctor can only create receptionists inside his own clinic.
            if (!current.IsSuperAdmin)
            {
                user.Role = UserRoles.Receptionist;
                user.ClinicID = current.ClinicID;
            }

            ServiceResult validation = Validate(user, isNew: true);
            if (!validation.Success)
                return ServiceResult<User>.Error(validation.Message);

            if (!PasswordHasher.MeetsPolicy(password, out string policyKey))
                return ServiceResult<User>.Error(L.T(policyKey, PasswordHasher.MinimumPasswordLength));

            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
                return ServiceResult<User>.ErrorKey("users.passwordMismatch");

            try
            {
                NormalizeUser(user);

                if (await UserDAL.UsernameExistsAsync(user.Username).ConfigureAwait(false))
                    return ServiceResult<User>.ErrorKey("users.validation.usernameExists");

                (string hash, string salt) = PasswordHasher.CreateHash(password!);
                user.PasswordHash = hash;
                user.PasswordSalt = salt;

                user.UserID = await UserDAL.InsertAsync(user).ConfigureAwait(false);

                // Fill the join-only clinic name for the caller.
                if (user.ClinicID.HasValue)
                {
                    Clinic? clinic = await ClinicDAL.GetByIdAsync(user.ClinicID.Value).ConfigureAwait(false);
                    user.ClinicName = clinic?.ClinicName;
                }

                await AuditBLL.LogAsync(
                    AuditBLL.ActionUserCreated,
                    "User '" + user.Username + "' created with role " + user.Role + ".",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID).ConfigureAwait(false);

                // A Doctor / SuperAdmin receives his recovery key immediately; the
                // plaintext key is only handed to the UI (shown once), never stored.
                if (RecoveryKeyBLL.CanUseRecoveryKey(user.Role))
                    await RecoveryKeyBLL.IssueForNewUserAsync(user).ConfigureAwait(false);

                return ServiceResult<User>.FromData(user, L.T("users.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not create the user.", ex);
                return ServiceResult<User>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Updates an existing account (never touches the password).</summary>
        public static async Task<ServiceResult> UpdateAsync(User user)
        {
            if (user == null) throw new ArgumentNullException(nameof(user));

            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult.FailKey("msg.noPermission");

            try
            {
                User? existing = await UserDAL.GetByIdAsync(user.UserID).ConfigureAwait(false);
                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                if (!PermissionService.CanManageUser(current, existing))
                    return ServiceResult.FailKey("users.cannotManage");

                // A Doctor may not promote anybody or move him to another clinic.
                if (!current.IsSuperAdmin)
                {
                    user.Role = UserRoles.Receptionist;
                    user.ClinicID = current.ClinicID;
                }

                ServiceResult validation = Validate(user, isNew: false);
                if (!validation.Success)
                    return ServiceResult.Fail(validation.Message);

                NormalizeUser(user);

                bool isSelf = current.UserID == existing.UserID;
                if (isSelf && !user.IsActive)
                    return ServiceResult.FailKey("users.cannotDeleteSelf");

                bool losesSuperAdmin = existing.IsSuperAdmin &&
                                       (!user.IsActive ||
                                        !string.Equals(user.Role, UserRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase));

                if (losesSuperAdmin)
                {
                    int activeAdmins = await UserDAL.CountActiveSuperAdminsAsync().ConfigureAwait(false);
                    if (existing.IsActive && activeAdmins <= 1)
                        return ServiceResult.FailKey("users.lastSuperAdmin");
                }

                if (!string.Equals(existing.Username, user.Username, StringComparison.OrdinalIgnoreCase) &&
                    await UserDAL.UsernameExistsAsync(user.Username, user.UserID).ConfigureAwait(false))
                {
                    return ServiceResult.FailKey("users.validation.usernameExists");
                }

                int affected = await UserDAL.UpdateAsync(user).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionUserUpdated,
                    "User '" + user.Username + "' updated (role " + user.Role +
                    ", active " + (user.IsActive ? "yes" : "no") + ").",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("users.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not update the user.", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Password / state
        // ------------------------------------------------------------------
        /// <summary>Sets a new password for an account (administrator reset).</summary>
        public static async Task<ServiceResult> ResetPasswordAsync(
            int userId,
            string? newPassword,
            string? confirmPassword)
        {
            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult.FailKey("msg.noPermission");

            try
            {
                User? target = await UserDAL.GetByIdAsync(userId).ConfigureAwait(false);
                if (target == null)
                    return ServiceResult.FailKey("msg.notFound");

                if (!PermissionService.CanManageUser(current, target))
                    return ServiceResult.FailKey("users.cannotManage");

                if (!PasswordHasher.MeetsPolicy(newPassword, out string policyKey))
                    return ServiceResult.Fail(L.T(policyKey, PasswordHasher.MinimumPasswordLength));

                if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
                    return ServiceResult.FailKey("users.passwordMismatch");

                (string hash, string salt) = PasswordHasher.CreateHash(newPassword!);

                await UserDAL.UpdatePasswordAsync(userId, hash, salt).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPasswordReset,
                    "Password reset for user '" + target.Username + "'.",
                    tableName: "Users",
                    recordId: userId,
                    clinicId: target.ClinicID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("users.passwordReset"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not reset the password of user " + userId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        /// <summary>Activates or deactivates an account.</summary>
        public static async Task<ServiceResult> SetActiveAsync(int userId, bool isActive)
        {
            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult.FailKey("msg.noPermission");

            try
            {
                User? target = await UserDAL.GetByIdAsync(userId).ConfigureAwait(false);
                if (target == null)
                    return ServiceResult.FailKey("msg.notFound");

                if (!PermissionService.CanManageUser(current, target))
                    return ServiceResult.FailKey("users.cannotManage");

                if (!isActive)
                {
                    if (current.UserID == target.UserID)
                        return ServiceResult.FailKey("users.cannotDeleteSelf");

                    if (target.IsSuperAdmin)
                    {
                        int activeAdmins = await UserDAL.CountActiveSuperAdminsAsync().ConfigureAwait(false);
                        if (activeAdmins <= 1)
                            return ServiceResult.FailKey("users.lastSuperAdmin");
                    }
                }

                await UserDAL.SetActiveAsync(userId, isActive).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    isActive ? AuditBLL.ActionUserActivated : AuditBLL.ActionUserDeactivated,
                    "User '" + target.Username + "' " + (isActive ? "activated" : "deactivated") + ".",
                    tableName: "Users",
                    recordId: userId,
                    clinicId: target.ClinicID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T(isActive ? "users.activated" : "users.deactivated"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not change the state of user " + userId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        /// <summary>Clears the failed attempts and the lockout of an account.</summary>
        public static async Task<ServiceResult> UnlockAsync(int userId)
        {
            User? current = Session.CurrentUser;
            if (current == null || !PermissionService.CurrentUserCan(Permission.UsersView))
                return ServiceResult.FailKey("msg.noPermission");

            try
            {
                User? target = await UserDAL.GetByIdAsync(userId).ConfigureAwait(false);
                if (target == null)
                    return ServiceResult.FailKey("msg.notFound");

                if (!PermissionService.CanManageUser(current, target))
                    return ServiceResult.FailKey("users.cannotManage");

                await UserDAL.ResetLoginStateAsync(userId).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionUserUnlocked,
                    "Account '" + target.Username + "' unlocked.",
                    tableName: "Users",
                    recordId: userId,
                    clinicId: target.ClinicID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("users.unlocked"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not unlock user " + userId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation / helpers
        // ------------------------------------------------------------------
        /// <summary>Validates the editable user fields (localized messages).</summary>
        public static ServiceResult Validate(User user, bool isNew)
        {
            if (user == null) return ServiceResult.FailKey("msg.invalidInput");

            string username = (user.Username ?? string.Empty).Trim();
            if (username.Length == 0)
                return ServiceResult.FailKey("users.validation.usernameRequired");

            if (username.Length < MinUsernameLength || username.Length > MaxUsernameLength)
                return ServiceResult.Fail(L.T("users.validation.usernameLength", MinUsernameLength, MaxUsernameLength));

            if (username.IndexOf(' ') >= 0)
                return ServiceResult.FailKey("users.validation.usernameSpaces");

            string fullName = (user.FullName ?? string.Empty).Trim();
            if (fullName.Length == 0)
                return ServiceResult.FailKey("users.validation.fullNameRequired");

            if (fullName.Length > MaxFullNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxFullNameLength));

            if (string.IsNullOrWhiteSpace(user.Role) ||
                Array.IndexOf(UserRoles.All, user.Role) < 0)
            {
                return ServiceResult.FailKey("users.validation.roleRequired");
            }

            if (!user.IsSuperAdmin && !user.ClinicID.HasValue)
                return ServiceResult.FailKey("users.validation.clinicRequired");

            if (user.IsSuperAdmin)
                user.ClinicID = null;

            if (isNew && user.UserID != 0)
                return ServiceResult.FailKey("msg.invalidInput");

            return ServiceResult.Ok();
        }

        /// <summary>True when the current user may create accounts at all.</summary>
        private static bool CanCreateUsers(User current)
        {
            return current.IsSuperAdmin
                ? PermissionService.CurrentUserCan(Permission.UsersManage)
                : PermissionService.CurrentUserCan(Permission.UsersManageReceptionists);
        }

        /// <summary>Trims the text fields and nulls the clinic of a SuperAdmin.</summary>
        private static void NormalizeUser(User user)
        {
            user.Username = (user.Username ?? string.Empty).Trim();
            user.FullName = (user.FullName ?? string.Empty).Trim();
            user.Role = (user.Role ?? string.Empty).Trim();

            if (user.IsSuperAdmin)
                user.ClinicID = null;
        }
    }
}
