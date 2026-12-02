using System;
using System.Collections.Generic;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Read-only snapshot of everything the future public booking website needs
    /// to show a clinic (no API is implemented in this stage).
    ///
    /// It is produced by <see cref="BLL.ClinicSettingsBLL.GetPublicProfileAsync"/>
    /// and contains only public data: no patient, no user and no financial data
    /// of the practice. Binary images are not embedded; the caller downloads
    /// them through the dedicated image / media methods.
    /// </summary>
    public sealed class ClinicPublicProfile
    {
        public int ClinicID { get; set; }

        public string ClinicName { get; set; } = string.Empty;

        /// <summary>Legacy short address.</summary>
        public string? Address { get; set; }

        /// <summary>Detailed address for the website.</summary>
        public string? AddressText { get; set; }

        public string? Phone { get; set; }

        public bool IsActive { get; set; }

        /// <summary>Content type of the binary logo (null when no logo is stored).</summary>
        public string? LogoContentType { get; set; }

        public bool HasLogo { get; set; }

        public string? GoogleMapsUrl { get; set; }

        public decimal? Latitude { get; set; }

        public decimal? Longitude { get; set; }

        public string? GooglePlaceId { get; set; }

        public decimal? GoogleRating { get; set; }

        public int? GoogleReviewCount { get; set; }

        public DateTime? GoogleRatingSyncedAt { get; set; }

        public decimal? ExamPrice { get; set; }

        public decimal? FollowUpPrice { get; set; }

        public int SlotMinutes { get; set; } = 15;

        public string? DoctorBio { get; set; }

        public string? DoctorSpecialty { get; set; }

        public string? DoctorExperience { get; set; }

        public string? DoctorPhotoContentType { get; set; }

        public bool HasDoctorPhoto { get; set; }

        /// <summary>Stored shifts (ordered by day and shift); empty means "not configured".</summary>
        public List<ClinicScheduleShift> Schedule { get; set; } = new();

        /// <summary>True when the clinic has no shift row and uses 08:00 - 21:45.</summary>
        public bool UsesDefaultSchedule { get; set; }

        /// <summary>Public gallery images (metadata only, ordered by SortOrder).</summary>
        public List<ClinicMedia> Media { get; set; } = new();

        /// <summary>True when at least one public image exists.</summary>
        public bool HasMedia => Media.Count > 0;
    }
}
