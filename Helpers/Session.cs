using System;
using ClinicManagement.Models;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Holds the state of the logged-in session (current user, clinic, role, language).
    ///
    /// Every DAL query on a clinical table must use <see cref="ClinicID"/> taken from
    /// this class, so a clinic can never read another clinic's data.
    /// </summary>
    public static class Session
    {
        private static User? _currentUser;

        /// <summary>Raised after a successful login.</summary>
        public static event EventHandler? SignedIn;

        /// <summary>Raised after logout / session expiry.</summary>
        public static event EventHandler? SignedOut;

        /// <summary>The logged-in user (null when nobody is logged in).</summary>
        public static User? CurrentUser
        {
            get => _currentUser;
            set => _currentUser = value;
        }

        /// <summary>Clinic of the current user (null for a SuperAdmin).</summary>
        public static int? ClinicID => _currentUser?.ClinicID;

        /// <summary>
        /// ClinicID that must be used in DAL queries.
        /// Throws when no clinic is selected (e.g. a SuperAdmin screen that must
        /// first choose a clinic, or an expired session).
        /// </summary>
        public static int ClinicIdRequired
        {
            get
            {
                int? clinicId = _currentUser?.ClinicID;
                if (clinicId is null || clinicId.Value <= 0)
                {
                    throw new InvalidOperationException(
                        "No clinic is selected for the current session. " +
                        "Clinical data can only be accessed inside a clinic.");
                }

                return clinicId.Value;
            }
        }

        /// <summary>Current role: "SuperAdmin", "Doctor", "Receptionist" or empty.</summary>
        public static string Role => _currentUser?.Role ?? string.Empty;

        public static string Username => _currentUser?.Username ?? string.Empty;

        public static string FullName => _currentUser?.FullName ?? string.Empty;

        public static string DisplayName => _currentUser?.DisplayName ?? string.Empty;

        public static string ClinicName => _currentUser?.ClinicName ?? string.Empty;

        public static bool IsAuthenticated => _currentUser != null;

        public static bool IsSuperAdmin => _currentUser?.IsSuperAdmin == true;

        public static bool IsDoctor => _currentUser?.IsDoctor == true;

        public static bool IsReceptionist => _currentUser?.IsReceptionist == true;

        /// <summary>
        /// UI language ("ar" / "en"). Reading returns the localization language;
        /// writing switches the language and persists it in appsettings.json.
        /// </summary>
        public static string Language
        {
            get => Localization.CurrentLanguage;
            set => Localization.SetLanguageAndSave(value);
        }

        /// <summary>True when the UI is right-to-left.</summary>
        public static bool IsRightToLeft => Localization.IsRightToLeft;

        /// <summary>Starts a session after a successful authentication.</summary>
        public static void SignIn(User user)
        {
            if (user == null) throw new ArgumentNullException(nameof(user));

            _currentUser = user;
            Logger.Info($"User '{user.Username}' (role {user.Role}, clinic {user.ClinicID?.ToString() ?? "NULL"}) signed in.");

            try
            {
                SignedIn?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Logger.Error("A SignedIn subscriber failed.", ex);
            }
        }

        /// <summary>Clears the session (logout).</summary>
        public static void SignOut()
        {
            string? username = _currentUser?.Username;
            _currentUser = null;

            if (!string.IsNullOrEmpty(username))
                Logger.Info($"User '{username}' signed out.");

            try
            {
                SignedOut?.Invoke(null, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                Logger.Error("A SignedOut subscriber failed.", ex);
            }
        }
    }
}
