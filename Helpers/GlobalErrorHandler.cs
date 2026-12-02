using System;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Global exception handler of the desktop application.
    ///
    /// It catches:
    ///  - <see cref="Application.ThreadException"/> (an exception thrown on the UI
    ///    thread inside the Windows Forms message loop),
    ///  - <see cref="AppDomain.UnhandledException"/> (a fatal exception on any
    ///    thread, after which the process ends),
    ///  - <see cref="TaskScheduler.UnobservedTaskException"/> (a faulted task that
    ///    nobody awaited — logged and observed, never shown to the user).
    ///
    /// In every case:
    ///  - the full exception (with stack trace) is written to the daily log file,
    ///  - the user sees ONE friendly localized message without technical details,
    ///  - a re-entrant failure (an exception while showing the message) can never
    ///    open an endless chain of dialogs.
    /// </summary>
    public static class GlobalErrorHandler
    {
        private static bool _installed;
        private static int _handling;
        private static readonly object SyncRoot = new object();

        /// <summary>Registers the three handlers (safe to call more than once).</summary>
        public static void Install()
        {
            lock (SyncRoot)
            {
                if (_installed) return;
                _installed = true;
            }

            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += OnThreadException;
            AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
            TaskScheduler.UnobservedTaskException += OnUnobservedTaskException;

            Logger.Info("Global exception handlers installed.");
        }

        /// <summary>
        /// Logs the exception and shows the localized message.
        /// <paramref name="fatal"/> adds the "restart the application" hint.
        /// </summary>
        public static void Handle(Exception? exception, bool fatal = false)
        {
            Logger.Error(fatal
                ? "Fatal application error (the process will end)."
                : "Unhandled application error.", exception);

            // Only one dialog at a time: a failing paint / handler cannot loop forever.
            if (Interlocked.Exchange(ref _handling, 1) == 1)
                return;

            try
            {
                string message = BuildMessage(exception, fatal);

                MessageBox.Show(message, L.T("common.error"), MessageBoxButtons.OK,
                    MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageOptions());
            }
            catch (Exception dialogException)
            {
                // Nothing else can be done if even the message box fails.
                Logger.Error("Could not show the error message.", dialogException);
            }
            finally
            {
                Interlocked.Exchange(ref _handling, 0);
            }
        }

        // ------------------------------------------------------------------
        //  Handlers
        // ------------------------------------------------------------------
        private static void OnThreadException(object sender, ThreadExceptionEventArgs e)
        {
            // The message loop keeps running: the user can save his work.
            Handle(e.Exception);
        }

        private static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
        {
            Handle(e.ExceptionObject as Exception, fatal: e.IsTerminating);

            try
            {
                Logger.Info("================ Application stop (fatal error) ====");
            }
            catch
            {
                // Logging failures are already swallowed by Logger.
            }
        }

        private static void OnUnobservedTaskException(object? sender, UnobservedTaskExceptionEventArgs e)
        {
            e.SetObserved();
            Logger.Error("Unobserved task exception.", e.Exception);
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        private static string BuildMessage(Exception? exception, bool fatal)
        {
            // A missing permission is not a crash: explain it precisely.
            if (exception is UnauthorizedAccessException)
                return L.T("msg.noPermission");

            string message = L.T("msg.error") +
                             Environment.NewLine + Environment.NewLine +
                             L.T("msg.unexpectedErrorHint", SafeLogPath()) +
                             Environment.NewLine +
                             L.T(fatal ? "msg.errorRestart" : "msg.errorContinue");

            return message;
        }

        private static string SafeLogPath()
        {
            try
            {
                return Logger.CurrentLogFile;
            }
            catch
            {
                return Logger.LogDirectory;
            }
        }

        private static MessageBoxOptions MessageOptions()
        {
            return Localization.IsRightToLeft
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;
        }
    }
}
