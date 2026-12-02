using System;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// The plaintext recovery key that was just generated.
    ///
    /// It is returned ONCE by <see cref="RecoveryKeyBLL"/> so the UI can show it
    /// (copy / print) and is never stored anywhere: the database only keeps a
    /// PBKDF2 hash and a random salt.
    /// </summary>
    public sealed class RecoveryKeyIssue
    {
        /// <summary>Username of the account the key belongs to.</summary>
        public string Username { get; init; } = string.Empty;

        /// <summary>Canonical key (24 unambiguous characters, no separators).</summary>
        public string RecoveryKey { get; init; } = string.Empty;

        /// <summary>Display form of the key: XXXX-XXXX-XXXX-XXXX-XXXX-XXXX.</summary>
        public string DisplayKey => RecoveryKeyBLL.FormatKey(RecoveryKey);
    }

    /// <summary>
    /// Password recovery with a Recovery Key (Doctor / SuperAdmin only).
    ///
    /// Rules:
    ///  - a key is 24 random characters out of an unambiguous alphabet
    ///    (no 0/O/1/I/L) and is displayed in six groups of four,
    ///  - only the PBKDF2 hash (HMAC-SHA256, 150 000 iterations) and a random
    ///    32-byte salt are stored,
    ///  - the key is generated when a Doctor / SuperAdmin is created, and for
    ///    existing accounts on their next login if they still have none,
    ///  - 5 wrong recovery attempts lock password recovery for 15 minutes,
    ///  - a wrong username and a wrong key return the same generic message,
    ///  - a Receptionist can never use the recovery key (his password is reset by
    ///    the doctor from the Users screen),
    ///  - every attempt, lockout, success and generation is written to the
    ///    audit log; the plaintext key never is.
    /// </summary>
    public static class RecoveryKeyBLL
    {
        /// <summary>Number of characters of a recovery key.</summary>
        public const int KeyCharacters = 24;

        /// <summary>Characters per group of the displayed key.</summary>
        public const int GroupLength = 4;

        /// <summary>Number of groups of the displayed key.</summary>
        public const int KeyGroups = KeyCharacters / GroupLength;

        /// <summary>Wrong recovery keys before password recovery is locked.</summary>
        public const int MaxFailedAttempts = 5;

        /// <summary>How long password recovery stays locked.</summary>
        public static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(15);

        /// <summary>
        /// Unambiguous alphabet: no 0 (zero), O, 1 (one), I or L, so the key can be
        /// read from paper and typed back without confusion.
        /// </summary>
        public const string Alphabet = "ABCDEFGHJKMNPQRSTUVWXYZ23456789";

        /// <summary>Separator of the displayed groups.</summary>
        public const char Separator = '-';

        /// <summary>Length of the displayed key (24 characters + 5 separators).</summary>
        public const int DisplayLength = KeyCharacters + KeyGroups - 1;

        // ------------------------------------------------------------------
        //  Key generation / formatting
        // ------------------------------------------------------------------
        /// <summary>
        /// Creates a new random key in canonical form (24 characters, no separators).
        /// Uses the cryptographic random generator (never System.Random).
        /// </summary>
        public static string GenerateKey()
        {
            var builder = new StringBuilder(KeyCharacters);

            for (int i = 0; i < KeyCharacters; i++)
                builder.Append(Alphabet[RandomNumberGenerator.GetInt32(Alphabet.Length)]);

            return builder.ToString();
        }

        /// <summary>
        /// Display form of a key: XXXX-XXXX-XXXX-XXXX-XXXX-XXXX.
        /// Accepts an already formatted or a canonical key.
        /// </summary>
        public static string FormatKey(string? key)
        {
            string normalized = NormalizeKey(key);
            if (normalized.Length == 0) return string.Empty;

            var builder = new StringBuilder(DisplayLength);

            for (int i = 0; i < normalized.Length; i++)
            {
                if (i > 0 && i % GroupLength == 0)
                    builder.Append(Separator);

                builder.Append(normalized[i]);
            }

            return builder.ToString();
        }

        /// <summary>
        /// Canonical form used for hashing and verification: upper case, everything
        /// that is not a letter or a digit is dropped, so the user may type the key
        /// with or without separators, spaces or lower case.
        /// </summary>
        public static string NormalizeKey(string? key)
        {
            if (string.IsNullOrEmpty(key)) return string.Empty;

            var builder = new StringBuilder(key.Length);

            foreach (char c in key)
            {
                if (char.IsLetterOrDigit(c))
                    builder.Append(char.ToUpperInvariant(c));
            }

            return builder.ToString();
        }

        /// <summary>True when the key has the expected number of usable characters.</summary>
        public static bool IsWellFormed(string? key)
        {
            return NormalizeKey(key).Length == KeyCharacters;
        }

        /// <summary>
        /// Only a Doctor or a SuperAdmin owns a recovery key.
        /// A Receptionist is excluded on purpose (no key is ever issued for him).
        /// </summary>
        public static bool CanUseRecoveryKey(string? role)
        {
            return string.Equals(role, UserRoles.Doctor, StringComparison.OrdinalIgnoreCase) ||
                   string.Equals(role, UserRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------
        //  Issuing keys
        // ------------------------------------------------------------------
        /// <summary>
        /// Generates a new key, stores only its hash + salt and audits the change.
        /// Used by the user creation flow and by the settings screen.
        /// </summary>
        internal static async Task<ServiceResult<RecoveryKeyIssue>> IssueCoreAsync(
            User target,
            string auditDetails)
        {
            try
            {
                string key = GenerateKey();
                (string hash, string salt) = PasswordHasher.CreateHash(key);

                await UserDAL.UpdateRecoveryKeyAsync(target.UserID, hash, salt).ConfigureAwait(false);

                // Keep the in-memory copy in sync (the caller may reuse the object).
                target.RecoveryKeyHash = hash;
                target.RecoveryKeySalt = salt;
                target.RecoveryFailedAttempts = 0;
                target.RecoveryLockoutUntil = null;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionRecoveryKeyGenerated,
                    auditDetails,
                    tableName: "Users",
                    recordId: target.UserID,
                    clinicId: target.ClinicID,
                    userId: target.UserID).ConfigureAwait(false);

                return ServiceResult<RecoveryKeyIssue>.FromData(new RecoveryKeyIssue
                {
                    Username = target.Username,
                    RecoveryKey = key
                });
            }
            catch (Exception ex)
            {
                Logger.Error("Could not issue the recovery key of user " + target.UserID + ".", ex);
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Called by <see cref="UserBLL.CreateAsync"/>: a new Doctor / SuperAdmin
        /// receives his recovery key immediately; the plaintext key is put on
        /// <see cref="User.IssuedRecoveryKey"/> so the UI can display it once.
        /// Never throws (a failure only removes the key, it never blocks the creation).
        /// </summary>
        internal static async Task IssueForNewUserAsync(User user)
        {
            if (user == null || !CanUseRecoveryKey(user.Role)) return;

            ServiceResult<RecoveryKeyIssue> result = await IssueCoreAsync(
                user,
                "A recovery key was generated when the account was created.").ConfigureAwait(false);

            if (result.Success && result.Data != null)
                user.IssuedRecoveryKey = result.Data.RecoveryKey;
        }

        /// <summary>
        /// Called after a successful login: an existing Doctor / SuperAdmin who has
        /// no recovery key yet gets one now (the login screen shows it once).
        /// Never throws: the login must not fail because of this.
        /// </summary>
        public static async Task EnsureKeyOnLoginAsync(User? user)
        {
            if (user == null || !CanUseRecoveryKey(user.Role) || user.HasRecoveryKey) return;

            try
            {
                ServiceResult<RecoveryKeyIssue> result = await IssueCoreAsync(
                    user,
                    "A recovery key was generated on the first login.").ConfigureAwait(false);

                if (result.Success && result.Data != null)
                    user.IssuedRecoveryKey = result.Data.RecoveryKey;
            }
            catch (Exception ex)
            {
                // IssueCoreAsync already swallows its own exceptions; this is a guard.
                Logger.Error("Could not prepare the recovery key after the login.", ex);
            }
        }

        /// <summary>
        /// Settings screen: generates a new key for the logged-in Doctor / SuperAdmin.
        /// The current password must be entered again (defence against an unattended
        /// session). The previous key stops working immediately.
        /// </summary>
        public static async Task<ServiceResult<RecoveryKeyIssue>> RegenerateForCurrentUserAsync(
            string? currentPassword)
        {
            User? current = Session.CurrentUser;
            if (current == null)
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("msg.sessionExpired");

            if (!CanUseRecoveryKey(current.Role))
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.notAllowed");

            if (string.IsNullOrEmpty(currentPassword))
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.currentPasswordRequired");

            try
            {
                // Re-read the account so the check uses the stored hash, never the
                // values the caller may have in memory.
                User? stored = await UserDAL.GetByIdAsync(current.UserID).ConfigureAwait(false);
                if (stored == null)
                    return ServiceResult<RecoveryKeyIssue>.ErrorKey("msg.notFound");

                if (!PasswordHasher.Verify(currentPassword, stored.PasswordHash, stored.PasswordSalt))
                {
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionRecoveryAttemptFailed,
                        "Recovery key regeneration refused: wrong current password.",
                        tableName: "Users",
                        recordId: stored.UserID,
                        clinicId: stored.ClinicID,
                        userId: stored.UserID).ConfigureAwait(false);

                    return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.wrongPassword");
                }

                return await IssueCoreAsync(
                    stored,
                    "A new recovery key was generated from the settings screen.").ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not regenerate the recovery key.", ex);
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Password recovery (login screen)
        // ------------------------------------------------------------------
        /// <summary>
        /// Resets the password of a Doctor / SuperAdmin with his recovery key.
        ///
        /// On success:
        ///  - the new password is stored (PBKDF2 + salt),
        ///  - the login lockout counters are cleared,
        ///  - the recovery counters are cleared,
        ///  - a NEW recovery key is generated and returned once (the used key stops
        ///    working immediately).
        /// The caller is not signed in automatically.
        /// </summary>
        public static async Task<ServiceResult<RecoveryKeyIssue>> RecoverPasswordAsync(
            string? username,
            string? recoveryKey,
            string? newPassword,
            string? confirmPassword)
        {
            string name = (username ?? string.Empty).Trim();
            string normalizedKey = NormalizeKey(recoveryKey);

            if (name.Length == 0 || normalizedKey.Length == 0 ||
                string.IsNullOrEmpty(newPassword) || string.IsNullOrEmpty(confirmPassword))
            {
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.required");
            }

            if (!PasswordHasher.MeetsPolicy(newPassword, out string policyKey))
                return ServiceResult<RecoveryKeyIssue>.Error(L.T(policyKey, PasswordHasher.MinimumPasswordLength));

            if (!string.Equals(newPassword, confirmPassword, StringComparison.Ordinal))
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("login.passwordMismatch");

            try
            {
                User? user = await UserDAL.GetByUsernameAsync(name).ConfigureAwait(false);

                // Unknown username: same generic message as a wrong key.
                if (user == null)
                {
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionRecoveryAttemptFailed,
                        "Password recovery refused: unknown username '" + name + "'.",
                        tableName: "Users").ConfigureAwait(false);

                    return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.invalid");
                }

                // A Receptionist has no recovery key: he is sent to the doctor.
                if (!CanUseRecoveryKey(user.Role))
                {
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionRecoveryAttemptFailed,
                        "Password recovery refused: the account is not a doctor or administrator (" +
                        user.Role + ").",
                        tableName: "Users",
                        recordId: user.UserID,
                        clinicId: user.ClinicID,
                        userId: user.UserID).ConfigureAwait(false);

                    return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.receptionist");
                }

                if (!user.IsActive)
                {
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionRecoveryAttemptFailed,
                        "Password recovery refused: the account is deactivated.",
                        tableName: "Users",
                        recordId: user.UserID,
                        clinicId: user.ClinicID,
                        userId: user.UserID).ConfigureAwait(false);

                    return ServiceResult<RecoveryKeyIssue>.ErrorKey("login.inactive");
                }

                if (user.IsRecoveryLockedOut)
                {
                    int remaining = Math.Max(1, user.RecoveryLockoutMinutesRemaining);

                    await AuditBLL.LogAsync(
                        AuditBLL.ActionRecoveryAttemptLocked,
                        "Password recovery refused: locked for " + remaining + " more minute(s).",
                        tableName: "Users",
                        recordId: user.UserID,
                        clinicId: user.ClinicID,
                        userId: user.UserID).ConfigureAwait(false);

                    return ServiceResult<RecoveryKeyIssue>.Error(L.T("recovery.locked", remaining));
                }

                bool keyMatches = user.HasRecoveryKey &&
                                  PasswordHasher.Verify(normalizedKey, user.RecoveryKeyHash, user.RecoveryKeySalt);

                if (!keyMatches)
                {
                    // An expired lockout starts a fresh counter.
                    int previousAttempts = user.RecoveryLockoutUntil.HasValue ? 0 : user.RecoveryFailedAttempts;
                    int attempts = previousAttempts + 1;

                    if (attempts >= MaxFailedAttempts)
                    {
                        DateTime lockoutUntil = DateTime.Now.Add(LockoutDuration);

                        await UserDAL.UpdateRecoveryStateAsync(user.UserID, attempts, lockoutUntil).ConfigureAwait(false);
                        await AuditBLL.LogAsync(
                            AuditBLL.ActionRecoveryAttemptLocked,
                            "Password recovery locked after " + attempts + " wrong recovery key(s).",
                            tableName: "Users",
                            recordId: user.UserID,
                            clinicId: user.ClinicID,
                            userId: user.UserID).ConfigureAwait(false);

                        return ServiceResult<RecoveryKeyIssue>.Error(
                            L.T("recovery.locked", (int)LockoutDuration.TotalMinutes));
                    }

                    await UserDAL.UpdateRecoveryStateAsync(user.UserID, attempts, null).ConfigureAwait(false);
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionRecoveryAttemptFailed,
                        "Wrong recovery key (attempt " + attempts + " of " + MaxFailedAttempts + ").",
                        tableName: "Users",
                        recordId: user.UserID,
                        clinicId: user.ClinicID,
                        userId: user.UserID).ConfigureAwait(false);

                    return ServiceResult<RecoveryKeyIssue>.ErrorKey("recovery.invalid");
                }

                // Correct key: new password + new key in one statement.
                string newRecoveryKey = GenerateKey();
                (string passwordHash, string passwordSalt) = PasswordHasher.CreateHash(newPassword!);
                (string keyHash, string keySalt) = PasswordHasher.CreateHash(newRecoveryKey);

                await UserDAL.UpdatePasswordAndRecoveryKeyAsync(
                    user.UserID, passwordHash, passwordSalt, keyHash, keySalt).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionRecoverySucceeded,
                    "The password was reset with the recovery key; a new recovery key was issued.",
                    tableName: "Users",
                    recordId: user.UserID,
                    clinicId: user.ClinicID,
                    userId: user.UserID).ConfigureAwait(false);

                return ServiceResult<RecoveryKeyIssue>.FromData(
                    new RecoveryKeyIssue { Username = user.Username, RecoveryKey = newRecoveryKey },
                    L.T("recovery.success"));
            }
            catch (Exception ex)
            {
                Logger.Error("Password recovery with a recovery key failed.", ex);
                return ServiceResult<RecoveryKeyIssue>.ErrorKey("msg.operationFailed");
            }
        }
    }
}
