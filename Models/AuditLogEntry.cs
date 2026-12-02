using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// One row of dbo.AuditLog together with the joined clinic / user names.
    ///
    /// AuditLog.ClinicID and AuditLog.UserID are nullable by design:
    ///  - a SuperAdmin action has no clinic,
    ///  - a failed login with an unknown user has no user.
    /// </summary>
    public class AuditLogEntry
    {
        /// <summary>AuditLog.LogID (BIGINT identity).</summary>
        public long LogID { get; set; }

        public int? ClinicID { get; set; }

        /// <summary>Joined Clinics.ClinicName (null for a SuperAdmin action).</summary>
        public string? ClinicName { get; set; }

        public int? UserID { get; set; }

        /// <summary>Joined Users.Username (null for an anonymous / failed login).</summary>
        public string? Username { get; set; }

        /// <summary>Technical action name stored in the database (e.g. "PatientCreated").</summary>
        public string Action { get; set; } = string.Empty;

        /// <summary>Table affected by the action (optional).</summary>
        public string? TableName { get; set; }

        /// <summary>Primary key of the affected row (optional).</summary>
        public int? RecordID { get; set; }

        /// <summary>Free-text details written by the BLL.</summary>
        public string? Details { get; set; }

        public DateTime LogDate { get; set; }
    }
}
