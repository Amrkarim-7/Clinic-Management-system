using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.Clinics.
    ///
    /// The class also carries the Stage 5 clinic-settings columns (public
    /// booking data, location, prices, doctor profile and the binary logo /
    /// doctor photo). The binary data is only loaded by the dedicated DAL
    /// methods (<see cref="DAL.ClinicSettingsDAL.GetLogoAsync"/> and
    /// <see cref="DAL.ClinicSettingsDAL.GetDoctorPhotoAsync"/>), so ordinary
    /// reads stay small.
    /// </summary>
    public class Clinic
    {
        public int ClinicID { get; set; }

        public string ClinicName { get; set; } = string.Empty;

        /// <summary>Legacy short address (kept for the old screens and printouts).</summary>
        public string? Address { get; set; }

        public string? Phone { get; set; }

        /// <summary>Path of the clinic logo file (optional, kept untouched).</summary>
        public string? LogoPath { get; set; }

        public bool IsActive { get; set; } = true;

        // ------------------------------------------------------------------
        //  Stage 5A - general information / public profile
        // ------------------------------------------------------------------
        /// <summary>Detailed address text shown on the public booking page.</summary>
        public string? AddressText { get; set; }

        /// <summary>Logo content type ("image/png" / "image/jpeg"); null when there is no logo.</summary>
        public string? LogoContentType { get; set; }

        /// <summary>Binary logo loaded only on demand (not by the ordinary reads).</summary>
        public byte[]? LogoData { get; set; }

        /// <summary>True when a binary logo is stored in the database.</summary>
        public bool HasLogo => LogoData != null && LogoData.Length > 0;

        // ------------------------------------------------------------------
        //  Stage 5A - location / Google data
        // ------------------------------------------------------------------
        public string? GoogleMapsUrl { get; set; }

        public decimal? Latitude { get; set; }

        public decimal? Longitude { get; set; }

        public string? GooglePlaceId { get; set; }

        public decimal? GoogleRating { get; set; }

        public int? GoogleReviewCount { get; set; }

        public DateTime? GoogleRatingSyncedAt { get; set; }

        // ------------------------------------------------------------------
        //  Stage 5A - prices / slot length
        // ------------------------------------------------------------------
        public decimal? ExamPrice { get; set; }

        public decimal? FollowUpPrice { get; set; }

        /// <summary>Appointment slot length in minutes (5 - 120, default 15).</summary>
        public int SlotMinutes { get; set; } = 15;

        // ------------------------------------------------------------------
        //  Stage 5A - doctor public profile
        // ------------------------------------------------------------------
        public string? DoctorBio { get; set; }

        public string? DoctorSpecialty { get; set; }

        public string? DoctorExperience { get; set; }

        /// <summary>Doctor photo content type ("image/png" / "image/jpeg"); null when there is no photo.</summary>
        public string? DoctorPhotoContentType { get; set; }

        /// <summary>Binary doctor photo loaded only on demand.</summary>
        public byte[]? DoctorPhotoData { get; set; }

        /// <summary>True when a doctor photo is stored in the database.</summary>
        public bool HasDoctorPhoto => DoctorPhotoData != null && DoctorPhotoData.Length > 0;

        public override string ToString() => ClinicName;
    }
}
