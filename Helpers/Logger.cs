using System;
using System.Globalization;
using System.IO;
using System.Text;
using System.Threading;

namespace ClinicManagement.Helpers
{
    /// <summary>Severity of a log entry.</summary>
    public enum LogLevel
    {
        Info,
        Warning,
        Error
    }

    /// <summary>
    /// Simple, thread-safe file logger.
    /// Writes one file per day inside the /Logs folder next to the executable:
    ///     Logs\2026-11-08.log
    /// The logger never throws: a logging failure must never crash the application.
    /// </summary>
    public static class Logger
    {
        private static readonly object SyncRoot = new object();
        private static readonly string LogsFolder =
            Path.Combine(AppContext.BaseDirectory, "Logs");

        private static bool _cleanupDone;

        /// <summary>Folder that contains the daily log files.</summary>
        public static string LogDirectory
        {
            get
            {
                try { Directory.CreateDirectory(LogsFolder); }
                catch { /* ignored: the logger must never throw */ }
                return LogsFolder;
            }
        }

        /// <summary>Full path of today's log file.</summary>
        public static string CurrentLogFile =>
            Path.Combine(LogDirectory, DateTime.Now.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture) + ".log");

        public static void Info(string message) => Write(LogLevel.Info, message, null);

        public static void Warn(string message) => Write(LogLevel.Warning, message, null);

        public static void Warning(string message) => Write(LogLevel.Warning, message, null);

        public static void Error(string message, Exception? exception = null) =>
            Write(LogLevel.Error, message, exception);

        public static void Log(LogLevel level, string message, Exception? exception = null) =>
            Write(level, message, exception);

        /// <summary>
        /// Appends one entry to today's log file.
        /// </summary>
        private static void Write(LogLevel level, string message, Exception? exception)
        {
            try
            {
                EnsureOldLogsCleaned();

                var builder = new StringBuilder(256);
                builder.Append('[')
                       .Append(DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss.fff", CultureInfo.InvariantCulture))
                       .Append("] [")
                       .Append(level.ToString().ToUpperInvariant())
                       .Append("] [T")
                       .Append(Thread.CurrentThread.ManagedThreadId)
                       .Append("] ")
                       .Append(message);

                if (exception != null)
                {
                    builder.AppendLine();
                    builder.Append("    ")
                           .Append(exception.GetType().FullName)
                           .Append(": ")
                           .AppendLine(exception.Message);
                    builder.AppendLine(exception.StackTrace);

                    Exception? inner = exception.InnerException;
                    int depth = 0;
                    while (inner != null && depth < 5)
                    {
                        builder.Append("    ---> ")
                               .Append(inner.GetType().FullName)
                               .Append(": ")
                               .AppendLine(inner.Message);
                        inner = inner.InnerException;
                        depth++;
                    }
                }

                builder.AppendLine();

                lock (SyncRoot)
                {
                    Directory.CreateDirectory(LogsFolder);
                    File.AppendAllText(CurrentLogFile, builder.ToString(), new UTF8Encoding(true));
                }
            }
            catch
            {
                // Intentionally swallowed: logging must never break the application.
            }
        }

        /// <summary>
        /// Deletes log files older than 30 days once per application run.
        /// </summary>
        private static void EnsureOldLogsCleaned()
        {
            if (_cleanupDone) return;
            _cleanupDone = true;

            try
            {
                Directory.CreateDirectory(LogsFolder);
                DateTime threshold = DateTime.Now.AddDays(-30);
                foreach (string file in Directory.GetFiles(LogsFolder, "*.log"))
                {
                    try
                    {
                        if (File.GetLastWriteTime(file) < threshold)
                            File.Delete(file);
                    }
                    catch
                    {
                        // Ignore files that are currently locked.
                    }
                }
            }
            catch
            {
                // Ignore cleanup problems.
            }
        }
    }
}
