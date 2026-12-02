using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Represents one row of dbo.ClinicScheduleShift.
    ///
    /// DayOfWeek uses the .NET <see cref="System.DayOfWeek"/> values:
    /// 0 = Sunday ... 6 = Saturday.
    /// ShiftNumber is 1 (first shift) or 2 (second shift).
    /// A day without rows is a day off. A clinic without any row keeps the
    /// legacy behaviour of 08:00 - 21:45 without restriction.
    /// </summary>
    public sealed class ClinicScheduleShift
    {
        /// <summary>First shift of the day.</summary>
        public const int FirstShift = 1;

        /// <summary>Second shift of the day (must start after the first one ends).</summary>
        public const int SecondShift = 2;

        public int ShiftID { get; set; }

        public int ClinicID { get; set; }

        /// <summary>0 = Sunday ... 6 = Saturday.</summary>
        public int DayOfWeek { get; set; }

        /// <summary>1 or 2.</summary>
        public int ShiftNumber { get; set; } = FirstShift;

        public TimeSpan OpenTime { get; set; }

        public TimeSpan CloseTime { get; set; }

        /// <summary>Duration of the shift (CloseTime - OpenTime).</summary>
        public TimeSpan Duration =>
            CloseTime > OpenTime ? CloseTime - OpenTime : TimeSpan.Zero;

        /// <summary>True when the stored times make a valid shift.</summary>
        public bool IsValid => CloseTime > OpenTime &&
                               OpenTime >= TimeSpan.Zero &&
                               CloseTime < TimeSpan.FromDays(1);

        /// <summary>True when the moment is inside the shift (end excluded).</summary>
        public bool Contains(TimeSpan timeOfDay) =>
            timeOfDay >= OpenTime && timeOfDay < CloseTime;

        /// <summary>Copy used when the caller edits a schedule without touching the grid data.</summary>
        public ClinicScheduleShift Clone()
        {
            return new ClinicScheduleShift
            {
                ShiftID = ShiftID,
                ClinicID = ClinicID,
                DayOfWeek = DayOfWeek,
                ShiftNumber = ShiftNumber,
                OpenTime = OpenTime,
                CloseTime = CloseTime
            };
        }

        public override string ToString() =>
            "Day " + DayOfWeek + " shift " + ShiftNumber + " " + OpenTime + "-" + CloseTime;
    }
}
