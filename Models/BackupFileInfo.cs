using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// One backup file found in the backup folder (used by the backup grid).
    /// The file itself is never opened by the application: SQL Server writes and
    /// reads it, the screen only lists it.
    /// </summary>
    public class BackupFileInfo
    {
        /// <summary>Full path of the .bak file.</summary>
        public string FullPath { get; set; } = string.Empty;

        /// <summary>File name without the folder.</summary>
        public string FileName { get; set; } = string.Empty;

        /// <summary>Creation time of the file (local time).</summary>
        public DateTime Created { get; set; }

        /// <summary>Size of the file in bytes.</summary>
        public long SizeBytes { get; set; }
    }
}
