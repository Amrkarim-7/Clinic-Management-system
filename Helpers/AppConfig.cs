using System;
using System.IO;
using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Database section of appsettings.json.
    /// </summary>
    public sealed class DatabaseSettings
    {
        public string Server { get; set; } = string.Empty;
        public string Database { get; set; } = "ClinicDB";
        public bool IntegratedSecurity { get; set; } = true;
        public string UserName { get; set; } = string.Empty;
        public string Password { get; set; } = string.Empty;
        public bool Encrypt { get; set; } = true;
        public bool TrustServerCertificate { get; set; } = true;
        public int ConnectTimeout { get; set; } = 15;

        public DatabaseSettings Clone()
        {
            return new DatabaseSettings
            {
                Server = Server,
                Database = Database,
                IntegratedSecurity = IntegratedSecurity,
                UserName = UserName,
                Password = Password,
                Encrypt = Encrypt,
                TrustServerCertificate = TrustServerCertificate,
                ConnectTimeout = ConnectTimeout
            };
        }
    }

    /// <summary>
    /// Application section of appsettings.json (language, printing, backup ...).
    /// </summary>
    public sealed class ApplicationSettings
    {
        /// <summary>"ar" or "en".</summary>
        public string Language { get; set; } = "ar";

        public string ReceiptPrinter { get; set; } = string.Empty;
        public string InvoicePrinter { get; set; } = string.Empty;
        public bool UseA4ForInvoices { get; set; } = true;
        public bool AutoBackupOnExit { get; set; }
        public string BackupFolder { get; set; } = string.Empty;

        /// <summary>Optional default clinic for single-clinic installations.</summary>
        public int? DefaultClinicID { get; set; }
    }

    /// <summary>
    /// Root object of appsettings.json.
    /// </summary>
    public sealed class AppSettings
    {
        /// <summary>
        /// Optional explicit connection string. When it is set it wins over the
        /// individual <see cref="Database"/> fields.
        /// </summary>
        public string ConnectionString { get; set; } = string.Empty;

        public DatabaseSettings Database { get; set; } = new DatabaseSettings();

        public ApplicationSettings Application { get; set; } = new ApplicationSettings();
    }

    /// <summary>
    /// Loads / saves appsettings.json and builds the SQL Server connection string.
    /// The file lives next to the executable (AppContext.BaseDirectory).
    /// </summary>
    public static class AppConfig
    {
        public const string FileName = "appsettings.json";

        private static readonly JsonSerializerOptions JsonOptions = new JsonSerializerOptions
        {
            WriteIndented = true,
            PropertyNameCaseInsensitive = true,
            ReadCommentHandling = JsonCommentHandling.Skip,
            AllowTrailingCommas = true,
            DefaultIgnoreCondition = JsonIgnoreCondition.Never,
            // Keep Arabic text readable inside the JSON file.
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        };

        private static readonly object SyncRoot = new object();
        private static AppSettings _settings = new AppSettings();

        /// <summary>Full path of the settings file.</summary>
        public static string FilePath => Path.Combine(AppContext.BaseDirectory, FileName);

        /// <summary>Current settings (never null).</summary>
        public static AppSettings Current => _settings;

        /// <summary>
        /// True when a connection string (explicit or built from the fields) exists.
        /// Used to detect the first run.
        /// </summary>
        public static bool IsConfigured =>
            !string.IsNullOrWhiteSpace(_settings.ConnectionString) ||
            !string.IsNullOrWhiteSpace(_settings.Database.Server);

        /// <summary>Connection string used by the DAL.</summary>
        public static string ConnectionString
        {
            get
            {
                if (!string.IsNullOrWhiteSpace(_settings.ConnectionString))
                    return _settings.ConnectionString.Trim();

                return BuildConnectionString(_settings.Database);
            }
        }

        /// <summary>
        /// Reads appsettings.json. A missing or unreadable file falls back to
        /// defaults instead of crashing the application.
        /// </summary>
        public static void Load()
        {
            lock (SyncRoot)
            {
                try
                {
                    if (!File.Exists(FilePath))
                    {
                        Logger.Warn("appsettings.json not found, using defaults: " + FilePath);
                        _settings = new AppSettings();
                        Save();
                        return;
                    }

                    string json = File.ReadAllText(FilePath, Encoding.UTF8);
                    AppSettings? loaded = JsonSerializer.Deserialize<AppSettings>(json, JsonOptions);

                    _settings = loaded ?? new AppSettings();
                    _settings.Database = _settings.Database ?? new DatabaseSettings();
                    _settings.Application = _settings.Application ?? new ApplicationSettings();

                    if (string.IsNullOrWhiteSpace(_settings.Database.Database))
                        _settings.Database.Database = "ClinicDB";
                    if (_settings.Database.ConnectTimeout <= 0)
                        _settings.Database.ConnectTimeout = 15;
                    if (string.IsNullOrWhiteSpace(_settings.Application.Language))
                        _settings.Application.Language = "ar";
                }
                catch (Exception ex)
                {
                    Logger.Error("Could not read appsettings.json, using defaults.", ex);
                    _settings = new AppSettings();
                }
            }
        }

        /// <summary>
        /// Writes appsettings.json atomically (temporary file + replace).
        /// </summary>
        public static void Save()
        {
            lock (SyncRoot)
            {
                try
                {
                    string directory = Path.GetDirectoryName(FilePath) ?? AppContext.BaseDirectory;
                    Directory.CreateDirectory(directory);

                    string json = JsonSerializer.Serialize(_settings, JsonOptions);
                    string tempFile = FilePath + ".tmp";

                    File.WriteAllText(tempFile, json, new UTF8Encoding(false));

                    if (File.Exists(FilePath))
                        File.Delete(FilePath);
                    File.Move(tempFile, FilePath);
                }
                catch (Exception ex)
                {
                    Logger.Error("Could not save appsettings.json.", ex);
                }
            }
        }

        /// <summary>
        /// Stores new database settings (from the Connection Settings form) and saves the file.
        /// </summary>
        public static void ApplyDatabaseSettings(DatabaseSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            lock (SyncRoot)
            {
                _settings.Database = settings.Clone();
                // An explicit connection string would override the new fields, so drop it.
                _settings.ConnectionString = string.Empty;
            }

            Save();
        }

        /// <summary>
        /// Stores the application preferences (language, printers, backup) edited on
        /// the Settings screen and saves the file. The caller applies the language to
        /// the UI (<see cref="Localization.SetLanguage(string?)"/>).
        /// </summary>
        public static void ApplyApplicationSettings(ApplicationSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            lock (SyncRoot)
            {
                _settings.Application = new ApplicationSettings
                {
                    Language = Localization.NormalizeLanguage(settings.Language),
                    ReceiptPrinter = settings.ReceiptPrinter ?? string.Empty,
                    InvoicePrinter = settings.InvoicePrinter ?? string.Empty,
                    UseA4ForInvoices = settings.UseA4ForInvoices,
                    AutoBackupOnExit = settings.AutoBackupOnExit,
                    BackupFolder = settings.BackupFolder ?? string.Empty,
                    DefaultClinicID = settings.DefaultClinicID
                };
            }

            Save();
        }

        /// <summary>Persists the selected UI language.</summary>
        public static void SetLanguage(string language)
        {
            lock (SyncRoot)
            {
                _settings.Application.Language = Localization.NormalizeLanguage(language);
            }

            Save();
        }

        /// <summary>
        /// Builds a connection string from the individual fields.
        /// Encrypt + TrustServerCertificate default to true so a local SQL Server
        /// with a self-signed certificate works out of the box.
        /// </summary>
        public static string BuildConnectionString(DatabaseSettings settings)
        {
            if (settings == null) throw new ArgumentNullException(nameof(settings));

            var builder = new SqlConnectionStringBuilder
            {
                DataSource = string.IsNullOrWhiteSpace(settings.Server) ? "." : settings.Server.Trim(),
                InitialCatalog = string.IsNullOrWhiteSpace(settings.Database) ? "ClinicDB" : settings.Database.Trim(),
                IntegratedSecurity = settings.IntegratedSecurity,
                Encrypt = settings.Encrypt,
                TrustServerCertificate = settings.TrustServerCertificate,
                ConnectTimeout = settings.ConnectTimeout > 0 ? settings.ConnectTimeout : 15,
                MultipleActiveResultSets = false,
                ApplicationName = "ClinicManagement"
            };

            if (!settings.IntegratedSecurity)
            {
                builder.UserID = settings.UserName ?? string.Empty;
                builder.Password = settings.Password ?? string.Empty;
            }

            return builder.ConnectionString;
        }
    }
}
