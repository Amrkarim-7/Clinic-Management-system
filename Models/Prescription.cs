using System;
using System.Collections.Generic;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.Prescriptions plus its medicine items.
    /// </summary>
    public class Prescription
    {
        public int PrescriptionID { get; set; }

        public int ClinicID { get; set; }

        public int PatientID { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? PatientName { get; set; }

        public int DoctorID { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? DoctorName { get; set; }

        public int? AppointmentID { get; set; }

        public string? Diagnosis { get; set; }

        public string? Notes { get; set; }

        public DateTime CreatedDate { get; set; }

        /// <summary>Number of medicine lines (filled by the grid query, no lines loaded).</summary>
        public int ItemCount { get; set; }

        /// <summary>Medicine lines belonging to this prescription.</summary>
        public List<PrescriptionItem> Items { get; set; } = new List<PrescriptionItem>();

        public override string ToString() => $"#{PrescriptionID} - {PatientName} - {CreatedDate:yyyy-MM-dd}";
    }
}
