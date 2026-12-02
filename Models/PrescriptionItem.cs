using System;
using System.Collections.Generic;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.PrescriptionItems (one medicine of a prescription).
    /// </summary>
    public class PrescriptionItem
    {
        public int ItemID { get; set; }

        public int PrescriptionID { get; set; }

        public string MedicineName { get; set; } = string.Empty;

        public string? Dose { get; set; }

        public string? Frequency { get; set; }

        public string? Duration { get; set; }

        public string? Instructions { get; set; }

        /// <summary>
        /// Non-persisted: the user was warned that this medicine matches one of
        /// the patient's allergies and explicitly confirmed adding it.
        /// </summary>
        public bool AllergyConfirmed { get; set; }

        /// <summary>Non-persisted: allergen terms of the patient that matched this medicine.</summary>
        public List<string> AllergyMatches { get; set; } = new List<string>();

        public override string ToString() => MedicineName;
    }
}
