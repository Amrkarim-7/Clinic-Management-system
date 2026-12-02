using System;
using System.Collections.Generic;

namespace ClinicManagement.Models
{
    /// <summary>
    /// State of one appointment slot built by <see cref="BLL.SlotService"/>.
    /// </summary>
    public enum SlotStatus
    {
        /// <summary>The slot can be booked.</summary>
        Free,

        /// <summary>Another active appointment already uses the slot.</summary>
        Booked,

        /// <summary>The slot is already in the past (today after the slot start, or a past date).</summary>
        Past,

        /// <summary>The clinic does not work on that day.</summary>
        DayOff
    }

    /// <summary>
    /// One time slot of one doctor on one day.
    ///
    /// The slot list is the single source of truth shared by the desktop booking
    /// dialog and the future public booking API: the UI only displays what the
    /// BLL built from dbo.ClinicScheduleShift, dbo.Clinics.SlotMinutes and the
    /// active appointments of the day.
    /// </summary>
    public sealed class ClinicSlot
    {
        public int ClinicID { get; set; }

        public int DoctorID { get; set; }

        /// <summary>Calendar day of the slot (time part is always 00:00).</summary>
        public DateTime Date { get; set; }

        public TimeSpan StartTime { get; set; }

        public TimeSpan EndTime { get; set; }

        public SlotStatus Status { get; set; } = SlotStatus.Free;

        /// <summary>The appointment that occupies the slot (null when free / past).</summary>
        public int? AppointmentID { get; set; }

        /// <summary>Patient of the occupying appointment (shown in the booking dialog).</summary>
        public string? PatientName { get; set; }

        /// <summary>Status of the occupying appointment (Booked, CheckedIn, ...).</summary>
        public string? AppointmentStatus { get; set; }

        public bool IsFree => Status == SlotStatus.Free;

        public bool IsBooked => Status == SlotStatus.Booked;

        public bool IsPast => Status == SlotStatus.Past;

        public bool IsDayOff => Status == SlotStatus.DayOff;

        /// <summary>Full date and time of the slot start.</summary>
        public DateTime StartDateTime => Date.Date + StartTime;

        /// <summary>Localization key of the slot state.</summary>
        public string StatusDisplayKey => Status switch
        {
            SlotStatus.Booked => "slots.status.booked",
            SlotStatus.Past => "slots.status.past",
            SlotStatus.DayOff => "slots.status.dayOff",
            _ => "slots.status.free"
        };

        public override string ToString() => StartTime + "-" + EndTime + " " + Status;
    }

    /// <summary>
    /// All slots of one doctor on one day, plus the counters the UI needs to
    /// explain why a day cannot be used (day off / full / already over).
    /// </summary>
    public sealed class ClinicDaySlots
    {
        public int ClinicID { get; set; }

        public int DoctorID { get; set; }

        public DateTime Date { get; set; }

        /// <summary>Slot length in minutes used to build the list.</summary>
        public int SlotMinutes { get; set; } = 15;

        /// <summary>True when the clinic has no shift on that weekday.</summary>
        public bool IsDayOff { get; set; }

        public List<ClinicSlot> Slots { get; set; } = new List<ClinicSlot>();

        public int FreeCount
        {
            get
            {
                int count = 0;
                foreach (ClinicSlot slot in Slots)
                {
                    if (slot.IsFree) count++;
                }
                return count;
            }
        }

        public int BookedCount
        {
            get
            {
                int count = 0;
                foreach (ClinicSlot slot in Slots)
                {
                    if (slot.IsBooked) count++;
                }
                return count;
            }
        }

        public int PastCount
        {
            get
            {
                int count = 0;
                foreach (ClinicSlot slot in Slots)
                {
                    if (slot.IsPast) count++;
                }
                return count;
            }
        }

        /// <summary>First free slot of the day, or null when there is none.</summary>
        public ClinicSlot? FirstFreeSlot
        {
            get
            {
                foreach (ClinicSlot slot in Slots)
                {
                    if (slot.IsFree) return slot;
                }
                return null;
            }
        }

        public bool HasFreeSlot => FirstFreeSlot != null;

        /// <summary>True when the clinic works that day but every slot is taken or over.</summary>
        public bool IsFull => !IsDayOff && Slots.Count > 0 && !HasFreeSlot;

        public override string ToString() =>
            Date.ToString("yyyy-MM-dd") + " slots=" + Slots.Count + " free=" + FreeCount;
    }

    /// <summary>
    /// Result of the "smart default" search: the day the user asked for and the
    /// nearest next day that still has a free slot.
    /// </summary>
    public sealed class SlotSearchResult
    {
        /// <summary>The day that was requested (may be a day off / full / over).</summary>
        public ClinicDaySlots Original { get; init; } = new ClinicDaySlots();

        /// <summary>
        /// The nearest day with a free slot. Equals <see cref="Original"/> when the
        /// requested day is usable; null when no free day was found.
        /// </summary>
        public ClinicDaySlots? Suggested { get; init; }

        /// <summary>Why the requested day could not be used (null when it is usable).</summary>
        public string? ReasonKey { get; init; }

        /// <summary>True when the suggestion is a different day.</summary>
        public bool HasSuggestion =>
            Suggested != null && Suggested.Date.Date != Original.Date.Date;

        /// <summary>True when a day with a free slot was found.</summary>
        public bool Found => Suggested != null;
    }
}
