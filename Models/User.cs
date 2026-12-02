using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Role names as stored in dbo.Users.Role (CHECK constraint values).
    /// </summary>
    public static class UserRoles
    {
        public const string SuperAdmin = "SuperAdmin";
        public const string Doctor = "Doctor";
        public const string Receptionist = "Receptionist";

        public static readonly string[] All = { SuperAdmin, Doctor, Receptionist };

        /// <summary>Localization key of the role display name.</summary>
        public static string ToDisplayKey(string? role)
        {
            return role switch
            {
                SuperAdmin => "common.superAdmin",
                Doctor => "common.doctor",
                Receptionist => "common.receptionist",
                _ => "common.none"
            };
        }
    }

    /// <summary>
    /// Values allowed by CK_Users_TimeFormat for the personal clock preference
    /// (dbo.Users.TimeFormat).
    /// </summary>
    public static class UserTimeFormats
    {
        /// <summary>12-hour clock with AM / PM (ص / م in Arabic). Default.</summary>
        public const string TwelveHour = "12h";

        /// <summary>24-hour clock (00:00 - 23:59).</summary>
        public const string TwentyFourHour = "24h";

        public static readonly string[] All = { TwelveHour, TwentyFourHour };

        /// <summary>True when the value is one of the two supported formats.</summary>
        public static bool IsKnown(string? format)
        {
            if (string.IsNullOrWhiteSpace(format)) return false;

            foreach (string allowed in All)
            {
                if (string.Equals(allowed, format.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Canonical format ("12h" / "24h"); anything unknown falls back to 12h.</summary>
        public static string Normalize(string? format)
        {
            return string.Equals((format ?? string.Empty).Trim(), TwentyFourHour, StringComparison.OrdinalIgnoreCase)
                ? TwentyFourHour
                : TwelveHour;
        }

        /// <summary>Localization key of the format display name.</summary>
        public static string ToDisplayKey(string? format)
        {
            return Normalize(format) == TwentyFourHour
                ? "settings.timeFormat24"
                : "settings.timeFormat12";
        }
    }

    /// <summary>
    /// Represents one row of dbo.Users.
    /// A SuperAdmin has <see cref="ClinicID"/> = null and is not tied to a clinic.
    /// </summary>
    public class User
    {
        public int UserID { get; set; }

        /// <summary>Null for a SuperAdmin.</summary>
        public int? ClinicID { get; set; }

        /// <summary>Filled by joins (not a column of dbo.Users).</summary>
        public string? ClinicName { get; set; }

        /// <summary>
        /// Filled by the join on dbo.Clinics: false when the clinic of the user is
        /// deactivated (such a user cannot log in). Always true for a SuperAdmin.
        /// </summary>
        public bool ClinicIsActive { get; set; } = true;

        public string Username { get; set; } = string.Empty;

        /// <summary>PBKDF2 hash (Base64). Never displayed in the UI.</summary>
        public string PasswordHash { get; set; } = string.Empty;

        /// <summary>Random per-user salt (Base64). Never displayed in the UI.</summary>
        public string PasswordSalt { get; set; } = string.Empty;

        public string FullName { get; set; } = string.Empty;

        /// <summary>One of <see cref="UserRoles"/>.</summary>
        public string Role { get; set; } = string.Empty;

        public bool IsActive { get; set; } = true;

        public int FailedAttempts { get; set; }

        /// <summary>Local server time until which the account is locked.</summary>
        public DateTime? LockoutUntil { get; set; }

        public DateTime CreatedDate { get; set; }

        /// <summary>
        /// UI theme of this user (dbo.Users.ThemeKey): "Green", "Graphite",
        /// "Teal", "Slate" or "Burgundy". NULL means the default theme ("Green").
        /// </summary>
        public string? ThemeKey { get; set; }

        /// <summary>
        /// Personal clock format (dbo.Users.TimeFormat): "12h" (default) or "24h".
        /// Applied to every screen and printout through
        /// <see cref="ClinicManagement.Helpers.Localization.FormatTime"/>.
        /// </summary>
        public string TimeFormat { get; set; } = UserTimeFormats.TwelveHour;

        /// <summary>
        /// PBKDF2 hash (Base64) of the password-recovery key.
        /// NULL / empty when the account has no recovery key yet (the key is issued
        /// at creation or on the next login for a Doctor / SuperAdmin).
        /// </summary>
        public string? RecoveryKeyHash { get; set; }

        /// <summary>Random per-user salt (Base64) of the recovery key. Never displayed.</summary>
        public string? RecoveryKeySalt { get; set; }

        /// <summary>Wrong recovery keys entered in a row (dbo.Users.RecoveryFailedAttempts).</summary>
        public int RecoveryFailedAttempts { get; set; }

        /// <summary>Local server time until which password recovery is locked (15 minutes).</summary>
        public DateTime? RecoveryLockoutUntil { get; set; }

        /// <summary>
        /// NOT a column of dbo.Users: the plaintext recovery key that was just
        /// generated (account creation, first login or regeneration). It exists only
        /// in memory so the UI can show it once; it is always cleared afterwards and
        /// never written to the database or to a log file.
        /// </summary>
        public string? IssuedRecoveryKey { get; set; }

        /// <summary>True when the account has a recovery key stored (hash + salt).</summary>
        public bool HasRecoveryKey =>
            !string.IsNullOrWhiteSpace(RecoveryKeyHash) && !string.IsNullOrWhiteSpace(RecoveryKeySalt);

        /// <summary>True while the 15-minute recovery lockout window is running.</summary>
        public bool IsRecoveryLockedOut =>
            RecoveryLockoutUntil.HasValue && RecoveryLockoutUntil.Value > DateTime.Now;

        /// <summary>Remaining recovery lockout time rounded up to whole minutes (0 when not locked).</summary>
        public int RecoveryLockoutMinutesRemaining
        {
            get
            {
                if (!IsRecoveryLockedOut) return 0;
                return (int)Math.Ceiling((RecoveryLockoutUntil!.Value - DateTime.Now).TotalMinutes);
            }
        }

        public bool IsSuperAdmin => string.Equals(Role, UserRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase);
        public bool IsDoctor => string.Equals(Role, UserRoles.Doctor, StringComparison.OrdinalIgnoreCase);
        public bool IsReceptionist => string.Equals(Role, UserRoles.Receptionist, StringComparison.OrdinalIgnoreCase);

        /// <summary>True while the account is inside the 5-minute lockout window.</summary>
        public bool IsLockedOut => LockoutUntil.HasValue && LockoutUntil.Value > DateTime.Now;

        /// <summary>Remaining lockout time rounded up to whole minutes (0 when not locked).</summary>
        public int LockoutMinutesRemaining
        {
            get
            {
                if (!IsLockedOut) return 0;
                return (int)Math.Ceiling((LockoutUntil!.Value - DateTime.Now).TotalMinutes);
            }
        }

        public string DisplayName => string.IsNullOrWhiteSpace(FullName) ? Username : FullName;

        public override string ToString() => $"{DisplayName} ({Role})";
    }
}
