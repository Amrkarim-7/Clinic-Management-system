using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.ClinicMedia (a public clinic image).
    ///
    /// <see cref="FileData"/> is only filled by the dedicated read method; the
    /// list read returns the metadata and the size (DATALENGTH) so a grid or an
    /// API can show the images without transferring every byte.
    /// </summary>
    public sealed class ClinicMedia
    {
        public int MediaID { get; set; }

        public int ClinicID { get; set; }

        /// <summary>Display order 1 - 4 (unique per clinic).</summary>
        public int SortOrder { get; set; }

        public string FileName { get; set; } = string.Empty;

        /// <summary>"image/jpeg" or "image/png" (enforced by the database too).</summary>
        public string ContentType { get; set; } = string.Empty;

        /// <summary>Image bytes; null when only the metadata was loaded.</summary>
        public byte[]? FileData { get; set; }

        public DateTime UploadedAt { get; set; }

        /// <summary>Size computed by SQL Server with DATALENGTH (metadata reads).</summary>
        public long StoredSize { get; set; }

        /// <summary>Size of the image in bytes (stored size, or the loaded bytes).</summary>
        public long FileSizeBytes => StoredSize > 0 ? StoredSize : FileData?.Length ?? 0;

        /// <summary>True when the image bytes are loaded in memory.</summary>
        public bool HasFileData => FileData != null && FileData.Length > 0;

        public override string ToString() => "#" + SortOrder + " " + FileName;
    }
}
