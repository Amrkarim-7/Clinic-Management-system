using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.PatientFiles.
    /// The binary content is stored inside the database (VARBINARY(MAX)).
    /// </summary>
    public class PatientFile
    {
        public int FileID { get; set; }

        public int ClinicID { get; set; }

        public int PatientID { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? PatientName { get; set; }

        public string FileName { get; set; } = string.Empty;

        /// <summary>Extension / MIME type such as "jpg", "png" or "pdf".</summary>
        public string? FileType { get; set; }

        /// <summary>File bytes. Null when a list query does not load the content.</summary>
        public byte[]? FileData { get; set; }

        public string? Description { get; set; }

        public DateTime UploadDate { get; set; }

        public int? UploadedBy { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? UploadedByName { get; set; }

        /// <summary>
        /// Size in bytes computed by SQL (DATALENGTH) when a list query runs
        /// without loading the content (null when unknown).
        /// </summary>
        public long? StoredSize { get; set; }

        /// <summary>Size in bytes of the loaded content (falls back to the SQL size).</summary>
        public long FileSizeBytes => FileData?.LongLength ?? StoredSize ?? 0;

        public override string ToString() => FileName;
    }
}
