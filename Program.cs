using System;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.UI;

namespace ClinicManagement
{
    /// <summary>
    /// Application entry point.
    ///
    /// Startup sequence:
    ///   1. initialize logging and global exception handlers,
    ///   2. load appsettings.json and the saved language,
    ///   3. make sure a working database connection exists (first-run
    ///      Connection Settings window),
    ///   4. one-time first-run setup of the SuperAdmin password,
    ///   5. login window → main shell; after a logout the login window is
    ///      shown again without restarting the application.
    /// </summary>
    internal static class Program
    {
        [STAThread]
        private static void Main()
        {
            Application.SetHighDpiMode(HighDpiMode.SystemAware);
            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);

            Logger.Info("================ Application start ================");

            // Global handlers: UI-thread exceptions, fatal AppDomain exceptions and
            // unobserved task exceptions (all logged + one friendly localized message).
            GlobalErrorHandler.Install();

            // Configuration + language (Arabic is the default).
            AppConfig.Load();
            Localization.SetLanguage(AppConfig.Current.Application.Language);

            if (!EnsureDatabaseConnection())
            {
                Logger.Info("Application closed: no usable database connection.");
                return;
            }

            if (!EnsureFirstRunSetup())
            {
                Logger.Info("Application closed during the first-run setup.");
                return;
            }

            try
            {
                RunLoginLoop();
            }
            catch (Exception ex)
            {
                GlobalErrorHandler.Handle(ex, fatal: true);
            }

            Logger.Info("================ Application stop ==================");
        }

        /// <summary>
        /// Verifies the configured connection. When no connection is configured
        /// (first run) or the connection cannot be opened, the Connection
        /// Settings window is shown until a working connection is saved or the
        /// user cancels.
        /// </summary>
        private static bool EnsureDatabaseConnection()
        {
            while (true)
            {
                if (!AppConfig.IsConfigured)
                {
                    using var firstRunForm = new ConnectionSettingsForm(firstRun: true);
                    if (firstRunForm.ShowDialog() != DialogResult.OK)
                        return false;
                }

                string connectionString = AppConfig.ConnectionString;
                DbConnectionTestResult result = Db.TestConnection(connectionString);

                if (result.Success)
                {
                    Db.Configure(connectionString);
                    Logger.Info("Database connection OK: " +
                                AppConfig.Current.Database.Server + "/" +
                                AppConfig.Current.Database.Database + ".");
                    return true;
                }

                Logger.Error("Startup connection test failed: " + result.Message);

                string message = L.T("conn.testFailed", result.Message) +
                                 Environment.NewLine + Environment.NewLine +
                                 L.T("conn.cannotContinue");

                MessageBox.Show(message, L.T("conn.title"), MessageBoxButtons.OK,
                    MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, RtlOptions());

                using var retryForm = new ConnectionSettingsForm(firstRun: false);
                if (retryForm.ShowDialog() != DialogResult.OK)
                    return false;
            }
        }

        /// <summary>
        /// One-time setup: when the seeded SuperAdmin still has the placeholder
        /// password (or no SuperAdmin exists at all) the setup dialog is shown.
        /// </summary>
        private static bool EnsureFirstRunSetup()
        {
            try
            {
                bool required = AuthBLL.IsFirstRunSetupRequiredAsync().GetAwaiter().GetResult();
                if (!required) return true;

                Logger.Info("First-run setup required: no usable SuperAdmin password.");

                using var setupForm = new FirstRunSetupForm();
                bool completed = setupForm.ShowDialog() == DialogResult.OK;

                if (!completed)
                    Logger.Warn("The first-run setup was cancelled.");

                return completed;
            }
            catch (Exception ex)
            {
                Logger.Error("The first-run setup check failed.", ex);

                MessageBox.Show(L.T("msg.error"), L.T("common.error"), MessageBoxButtons.OK,
                    MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, RtlOptions());

                return false;
            }
        }

        /// <summary>
        /// Login → shell loop. The application only exits when the user closes
        /// the login window (or cancels it) or closes the shell window.
        /// </summary>
        private static void RunLoginLoop()
        {
            while (true)
            {
                using (var loginForm = new LoginForm())
                {
                    if (loginForm.ShowDialog() != DialogResult.OK)
                        return;
                }

                using var mainForm = new MainForm();
                Application.Run(mainForm);

                if (!mainForm.LogoutRequested)
                    return;

                Logger.Info("Logged out: returning to the login window.");
            }
        }

        private static MessageBoxOptions RtlOptions()
        {
            return Localization.IsRightToLeft
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;
        }
    }
}
