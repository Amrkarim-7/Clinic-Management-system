using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// One binary image of a clinic (logo or doctor photo). The bytes are only
    /// loaded by the dedicated DAL methods, never by the ordinary clinic reads.
    /// </summary>
    public sealed class ClinicImage
    {
        public byte[]? Data { get; set; }

        /// <summary>"image/png" / "image/jpeg" (or whatever the database holds).</summary>
        public string? ContentType { get; set; }

        /// <summary>True when image bytes are present.</summary>
        public bool HasImage => Data != null && Data.Length > 0;

        /// <summary>Size of the image in bytes.</summary>
        public long SizeBytes => Data?.Length ?? 0;

        public static ClinicImage Empty => new ClinicImage();
    }
}
