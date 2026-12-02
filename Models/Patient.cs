using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.Patients.
    /// Age is never stored: it is always calculated from <see cref="DateOfBirth"/>.
    /// </summary>
    public class Patient
    {
        public int PatientID { get; set; }

        public int ClinicID { get; set; }

        public string FullName { get; set; } = string.Empty;

        public DateTime DateOfBirth { get; set; }

        /// <summary>"Male" or "Female" (CHECK constraint values).</summary>
        public string Gender { get; set; } = string.Empty;

        public string? Phone { get; set; }

        public string? Address { get; set; }

        public decimal? HeightCm { get; set; }

        public decimal? WeightKg { get; set; }

        public string? ChronicDiseases { get; set; }

        public string? Allergies { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; }

        /// <summary>
        /// 'Internal' (desktop application) or 'Web' (future booking website).
        /// The database defaults to 'Internal'; editing a patient never changes it.
        /// </summary>
        public string Source { get; set; } = RecordSources.Internal;

        /// <summary>Soft delete flag: hidden from the UI but kept in the database.</summary>
        public bool IsDeleted { get; set; }

        /// <summary>
        /// File number shown in the patients grid. The fixed schema has no
        /// PatientNumber column, so the identity PatientID is used as the file
        /// number (unique per clinic and never reused).
        /// </summary>
        public int PatientNumber => PatientID;

        public bool IsMale => string.Equals(Gender, "Male", StringComparison.OrdinalIgnoreCase);

        public bool HasAllergies => !string.IsNullOrWhiteSpace(Allergies);

        public bool HasChronicDiseases => !string.IsNullOrWhiteSpace(ChronicDiseases);

        /// <summary>True when the record was created through the public website.</summary>
        public bool IsWebSource =>
            string.Equals(RecordSources.Normalize(Source), RecordSources.Web, StringComparison.OrdinalIgnoreCase);

        /// <summary>Localization key of the record source label.</summary>
        public string SourceDisplayKey => RecordSources.ToDisplayKey(Source);

        /// <summary>Full years between DateOfBirth and today.</summary>
        public int Age
        {
            get
            {
                DateTime today = DateTime.Today;
                int age = today.Year - DateOfBirth.Year;
                if (DateOfBirth.Date > today.AddYears(-age)) age--;
                return age < 0 ? 0 : age;
            }
        }

        /// <summary>Body mass index (weight / height^2). Null when height or weight is missing.</summary>
        public decimal? Bmi
        {
            get
            {
                if (HeightCm is null || WeightKg is null) return null;
                if (HeightCm <= 0 || WeightKg <= 0) return null;
                decimal heightMeters = HeightCm.Value / 100m;
                return Math.Round(WeightKg.Value / (heightMeters * heightMeters), 1);
            }
        }

        public override string ToString() => FullName;
    }
}
