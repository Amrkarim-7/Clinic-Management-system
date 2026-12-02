using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Authentication and account-security rules.
    ///
    ///  - Passwords are verified with PBKDF2 (HMAC-SHA256, 150 000 iterations).
    ///  - After <see cref="MaxFailedAttempts"/> failed logins the account is locked
    ///    for <see cref="LockoutDuration"/> (5 minutes).
    ///  - Every login, failed login, lockout and first-run setup is written to
    ///    dbo.AuditLog.
    ///  - The BLL never shows message boxes: it returns a <see cref="ServiceResult{T}"/>.
    /// </summary>
    public static class AuthBLL
    {
        /// <summary>Failed attempts before the account is locked.</summary>
        public const int MaxFailedAttempts = 5;

        /// <summary>Lockout duration after too many failed attempts.</summary>
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);

        /// <summary>Default username created when the database has no SuperAdmin at all.</summary>
        public const string DefaultAdminUsername = "admin";

        // ------------------------------------------------------------------
        //  Login
        // ------------------------------------------------------------------
        /// <summary>
        /// Verifies the credentials, applies the lockout rule and starts the session.
        /// Returns the authenticated user (with the clinic name) on success.
        /// </summary>
        public static async Task<ServiceResult<User>> LoginAsync(string? username, string? password)
        {
            string name = (username ?? string.Empty).Trim();

            if (name.Length == 0 || string.IsNullOrEmpty(password))
                return ServiceResult<User>.ErrorKey("login.required");

            User? user = await UserDAL.GetByUsernameAsync(name).ConfigureAwait(false);

            if (user == null)
            {
                await AuditBLL.LogAsync(
                    AuditBLL.ActionLoginFailed,
                    "Unknown username '" + name + "'.",
                    tableName: "Users").ConfigureAwait(false);

                return ServiceResult<User>.ErrorKey("login.failed");
            }

            // The Phase 1 seed account still has the placeholder hash: the
            // first-run setup has not been completed yet.
            if (PasswordHasher.IsPlaceholder(user.PasswordHash) || PasswordHasher.IsPlaceholder(user.PasswordSalt))
            {
                await AuditBLL.LogAsync(
                    AuditBLL.ActionLoginFailed,
                    "Login refused: the account still uses the placeholder password.",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID,
                    userId: user.UserID).ConfigureAwait(false);

                return ServiceResult<User>.ErrorKey("login.setupRequired");
            }

            if (!user.IsActive)
            {
                await AuditBLL.LogAsync(
                    AuditBLL.ActionLoginFailed,
                    "Login refused: the account is deactivated.",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID,
                    userId: user.UserID).ConfigureAwait(false);

                return ServiceResult<User>.ErrorKey("login.inactive");
            }

            if (user.IsLockedOut)
            {
                int minutes = Math.Max(1, user.LockoutMinutesRemaining);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionLoginLocked,
                    "Login refused: the account is locked for " + minutes + " more minute(s).",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID,
                    userId: user.UserID).ConfigureAwait(false);

                return ServiceResult<User>.Error(L.T("login.locked", minutes));
            }

            if (!PasswordHasher.Verify(password, user.PasswordHash, user.PasswordSalt))
            {
                // An expired lockout starts a fresh counter.
                int previousAttempts = user.LockoutUntil.HasValue ? 0 : user.FailedAttempts;
                int attempts = previousAttempts + 1;

                if (attempts >= MaxFailedAttempts)
                {
                    DateTime lockoutUntil = DateTime.Now.Add(LockoutDuration);

                    await UserDAL.UpdateLoginStateAsync(user.UserID, attempts, lockoutUntil).ConfigureAwait(false);
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionLoginLocked,
                        "Account locked after " + attempts + " failed attempts.",
                        tableName: "Users",
                        recordId: user.UserID,
                        clinicId: user.ClinicID,
                        userId: user.UserID).ConfigureAwait(false);

                    return ServiceResult<User>.Error(
                        L.T("login.locked", (int)LockoutDuration.TotalMinutes));
                }

                await UserDAL.UpdateLoginStateAsync(user.UserID, attempts, null).ConfigureAwait(false);
                await AuditBLL.LogAsync(
                    AuditBLL.ActionLoginFailed,
                    "Wrong password (attempt " + attempts + " of " + MaxFailedAttempts + ").",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID,
                    userId: user.UserID).ConfigureAwait(false);

                return ServiceResult<User>.Error(L.T("login.attemptsLeft", MaxFailedAttempts - attempts));
            }

            // Correct password: clear the failure counter before anything else.
            await UserDAL.ResetLoginStateAsync(user.UserID).ConfigureAwait(false);

            // A deactivated clinic blocks all of its users.
            if (user.ClinicID.HasValue && !user.ClinicIsActive)
            {
                await AuditBLL.LogAsync(
                    AuditBLL.ActionLoginFailed,
                    "Login refused: the clinic is deactivated.",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID,
                    userId: user.UserID).ConfigureAwait(false);

                return ServiceResult<User>.ErrorKey("login.clinicInactive");
            }

            Session.SignIn(user);

            // Apply the theme saved for this user right after the login
            // (before the shell is created, so it never flashes another theme).
            UiStyle.SetTheme(user.ThemeKey);

            // Apply the personal 12h / 24h clock of this user before any screen
            // is created, so every grid, preview and printout uses it immediately.
            Localization.SetTimeFormat(user.TimeFormat);

            // A Doctor / SuperAdmin without a recovery key receives one now and the
            // login screen shows it once (only the PBKDF2 hash is stored).
            await RecoveryKeyBLL.EnsureKeyOnLoginAsync(user).ConfigureAwait(false);

            await AuditBLL.LogAsync(
                AuditBLL.ActionLogin,
                "Signed in as " + user.Role + ".",
                tableName: "Users",
                recordId: user.UserID,
                clinicId: user.ClinicID,
                userId: user.UserID).ConfigureAwait(false);

            return ServiceResult<User>.FromData(user, L.T("login.welcomeBack", user.DisplayName));
        }

        /// <summary>Ends the session and writes the audit entry.</summary>
        public static async Task LogoutAsync()
        {
            if (Session.IsAuthenticated)
            {
                await AuditBLL.LogAsync(
                    AuditBLL.ActionLogout,
                    "Signed out.",
                    tableName: "Users",
                    recordId: Session.CurrentUser?.UserID).ConfigureAwait(false);
            }

            Session.SignOut();
        }

        // ------------------------------------------------------------------
        //  First-run setup
        // ------------------------------------------------------------------
        /// <summary>
        /// True when the application still needs the one-time SuperAdmin password
        /// setup (seed placeholder hash, or no SuperAdmin at all).
        /// </summary>
        public static async Task<bool> IsFirstRunSetupRequiredAsync()
        {
            User? placeholder = await UserDAL.GetPlaceholderSuperAdminAsync().ConfigureAwait(false);
            if (placeholder != null) return true;

            int superAdmins = await UserDAL.CountSuperAdminsAsync().ConfigureAwait(false);
            return superAdmins == 0;
        }

        /// <summary>
        /// Username suggested by the first-run setup form: the seeded SuperAdmin
        /// username when the placeholder is still there, otherwise "admin".
        /// </summary>
        public static async Task<string> GetPendingSetupUsernameAsync()
        {
            User? placeholder = await UserDAL.GetPlaceholderSuperAdminAsync().ConfigureAwait(false);
            return placeholder?.Username ?? DefaultAdminUsername;
        }

        /// <summary>
        /// Clinic name shown on the login screen. Only meaningful for a
        /// single-clinic installation (returns an empty string otherwise).
        /// Never throws: the login screen must keep working without it.
        /// </summary>
        public static async Task<string> GetDefaultClinicNameAsync()
        {
            try
            {
                List<Clinic> clinics = await ClinicDAL.GetAllAsync(includeInactive: false).ConfigureAwait(false);
                return clinics.Count == 1 ? clinics[0].ClinicName : string.Empty;
            }
            catch (Exception ex)
            {
                Logger.Error("Could not read the clinic name for the login screen.", ex);
                return string.Empty;
            }
        }

        /// <summary>
        /// One-time setup: replaces the placeholder hash of the seeded SuperAdmin
        /// (or creates the default "admin" account when no SuperAdmin exists).
        /// </summary>
        public static async Task<ServiceResult<User>> SetupSuperAdminAsync(
            string? username,
            string? password,
            string? confirmPassword)
        {
            string name = (username ?? string.Empty).Trim();

            if (name.Length == 0)
                return ServiceResult<User>.ErrorKey("users.validation.usernameRequired");

            if (name.Length > 50)
                return ServiceResult<User>.Error(L.T("validation.maxLength", 50));

            if (!PasswordHasher.MeetsPolicy(password, out string policyKey))
                return ServiceResult<User>.Error(L.T(policyKey, PasswordHasher.MinimumPasswordLength));

            if (!string.Equals(password, confirmPassword, StringComparison.Ordinal))
                return ServiceResult<User>.ErrorKey("login.passwordMismatch");

            User? placeholder = await UserDAL.GetPlaceholderSuperAdminAsync().ConfigureAwait(false);

            if (placeholder != null)
            {
                bool renamed = !string.Equals(placeholder.Username, name, StringComparison.OrdinalIgnoreCase);
                if (renamed && await UserDAL.UsernameExistsAsync(name, placeholder.UserID).ConfigureAwait(false))
                    return ServiceResult<User>.ErrorKey("users.validation.usernameExists");

                (string hash, string salt) = PasswordHasher.CreateHash(password!);

                placeholder.Username = name;
                placeholder.PasswordHash = hash;
                placeholder.PasswordSalt = salt;
                placeholder.Role = UserRoles.SuperAdmin;
                placeholder.ClinicID = null;
                placeholder.IsActive = true;
                if (string.IsNullOrWhiteSpace(placeholder.FullName))
                    placeholder.FullName = L.T("common.superAdmin");

                await UserDAL.UpdateAsync(placeholder).ConfigureAwait(false);
                await UserDAL.UpdatePasswordAsync(placeholder.UserID, hash, salt).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionFirstRunSetup,
                    "The administrator password was set (username '" + name + "').",
                    tableName: "Users",
                    recordId: placeholder.UserID,
                    clinicId: null,
                    userId: placeholder.UserID).ConfigureAwait(false);

                return ServiceResult<User>.FromData(placeholder, L.T("login.setupComplete"));
            }

            // No placeholder left: only allowed when there is no SuperAdmin at all.
            int superAdmins = await UserDAL.CountSuperAdminsAsync().ConfigureAwait(false);
            if (superAdmins > 0)
                return ServiceResult<User>.ErrorKey("login.setupNotRequired");

            if (await UserDAL.UsernameExistsAsync(name).ConfigureAwait(false))
                return ServiceResult<User>.ErrorKey("users.validation.usernameExists");

            (string newHash, string newSalt) = PasswordHasher.CreateHash(password!);

            var admin = new User
            {
                ClinicID = null,
                Username = name,
                PasswordHash = newHash,
                PasswordSalt = newSalt,
                FullName = L.T("common.superAdmin"),
                Role = UserRoles.SuperAdmin,
                IsActive = true
            };

            admin.UserID = await UserDAL.InsertAsync(admin).ConfigureAwait(false);

            await AuditBLL.LogAsync(
                AuditBLL.ActionFirstRunSetup,
                "A new SuperAdmin account was created (username '" + name + "').",
                tableName: "Users",
                recordId: admin.UserID,
                clinicId: null,
                userId: admin.UserID).ConfigureAwait(false);

            return ServiceResult<User>.FromData(admin, L.T("login.setupComplete"));
        }
    }
}
