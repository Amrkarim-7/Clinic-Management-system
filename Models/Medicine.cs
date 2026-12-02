using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.EgyptianMedicines.
    /// The catalogue is global (shared by all clinics) and has no ClinicID.
    /// </summary>
    public class Medicine
    {
        public int MedicineID { get; set; }

        public string TradeNameEn { get; set; } = string.Empty;

        public string TradeNameAr { get; set; } = string.Empty;

        public string? ActiveIngredient { get; set; }

        /// <summary>Tablet, Syrup, Injection, Cream ...</summary>
        public string? Form { get; set; }

        /// <summary>e.g. "500 mg".</summary>
        public string? Strength { get; set; }

        /// <summary>Trade name in the requested language ("ar" or "en").</summary>
        public string DisplayName(string language)
        {
            if (string.Equals(language, "ar", StringComparison.OrdinalIgnoreCase) && !string.IsNullOrWhiteSpace(TradeNameAr))
                return TradeNameAr;
            return TradeNameEn;
        }

        /// <summary>Combined label used in autocomplete lists, e.g. "Panadol (Paracetamol) 500 mg".</summary>
        public string SearchLabel(string language)
        {
            string name = DisplayName(language);
            string ingredient = string.IsNullOrWhiteSpace(ActiveIngredient) ? string.Empty : $" ({ActiveIngredient})";
            string strength = string.IsNullOrWhiteSpace(Strength) ? string.Empty : $" {Strength}";
            return name + ingredient + strength;
        }

        public override string ToString() => TradeNameEn;
    }
}
