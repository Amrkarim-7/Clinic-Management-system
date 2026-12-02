using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Values of dbo.Appointments.Source and dbo.Patients.Source.
    ///
    /// 'Internal' = created inside the desktop application.
    /// 'Web'      = created by the future public booking website / API.
    ///
    /// The column is NOT NULL with default 'Internal'; existing flows keep that
    /// value and do not have to care about it.
    /// </summary>
    public static class RecordSources
    {
        public const string Internal = "Internal";
        public const string Web = "Web";

        public static readonly string[] All = { Internal, Web };

        /// <summary>True when the value is one of the allowed sources.</summary>
        public static bool IsValid(string? source)
        {
            if (string.IsNullOrWhiteSpace(source)) return false;
            foreach (string allowed in All)
            {
                if (string.Equals(allowed, source.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }
            return false;
        }

        /// <summary>Canonical value; unknown / empty becomes 'Internal'.</summary>
        public static string Normalize(string? source)
        {
            if (string.IsNullOrWhiteSpace(source)) return Internal;
            string value = source.Trim();
            return string.Equals(value, Web, StringComparison.OrdinalIgnoreCase) ? Web : Internal;
        }

        /// <summary>Localization key of the source label.</summary>
        public static string ToDisplayKey(string? source)
        {
            return string.Equals(Normalize(source), Web, StringComparison.OrdinalIgnoreCase)
                ? "source.web"
                : "source.internal";
        }
    }
}
