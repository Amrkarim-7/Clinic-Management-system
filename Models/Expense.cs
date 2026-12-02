using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.Expenses.
    /// </summary>
    public class Expense
    {
        public int ExpenseID { get; set; }

        public int ClinicID { get; set; }

        public string ItemName { get; set; } = string.Empty;

        /// <summary>Business day of the expense (DATE column).</summary>
        public DateTime ExpenseDate { get; set; }

        public decimal Amount { get; set; }

        public string? Description { get; set; }

        public int CreatedBy { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? CreatedByName { get; set; }

        public override string ToString() => $"{ItemName} - {Amount:N2}";
    }
}
