using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Single source of truth for the appointment slots of one doctor.
    ///
    /// A slot list is built from:
    ///  - dbo.ClinicScheduleShift (one or two shifts per weekday; no row = day off),
    ///  - dbo.Clinics.SlotMinutes (slot length in minutes),
    ///  - the active appointments of that day (Booked / CheckedIn / Completed /
    ///    PendingConfirmation block a slot; Cancelled and NoShow free it again).
    ///
    /// Each slot is marked Free, Booked (with the patient name), Past (today
    /// only, or a past date) or DayOff. The same service is meant to be reused by
    /// the future public booking API, so the public
    /// <see cref="GetSlotsAsync(int,int,DateTime)"/> overload takes explicit ids
    /// and has no screen permission check.
    ///
    /// The "smart default" helper (<see cref="SuggestAsync(int,int,DateTime,int)"/>)
    /// returns the nearest next day with a free slot and the reason why the
    /// requested day cannot be used (day off, day over, fully booked).
    /// </summary>
    public static class SlotService
    {
        /// <summary>Default number of days searched by the smart default.</summary>
        public const int DefaultSearchDays = 14;

        /// <summary>Upper bound of the smart-default search.</summary>
        public const int MaxSearchDays = 60;

        // ------------------------------------------------------------------
        //  Slot list
        // ------------------------------------------------------------------
        /// <summary>
        /// Builds the slots of one doctor on one day. No permission check: this is
        /// the read model the future booking API will use. The desktop screens use
        /// the session overload below.
        /// </summary>
        public static async Task<ServiceResult<ClinicDaySlots>> GetSlotsAsync(
            int clinicId,
            int doctorId,
            DateTime date)
        {
            if (clinicId <= 0 || doctorId <= 0)
                return ServiceResult<ClinicDaySlots>.ErrorKey("msg.invalidInput");

            try
            {
                int slotMinutes = await GetSlotMinutesAsync(clinicId).ConfigureAwait(false);
                List<ClinicScheduleShift> allShifts = await LoadScheduleAsync(clinicId).ConfigureAwait(false);

                ClinicDaySlots day = await BuildDayAsync(
                    clinicId, doctorId, date.Date, slotMinutes, allShifts).ConfigureAwait(false);

                return ServiceResult<ClinicDaySlots>.FromData(day);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not build the appointment slots of clinic " + clinicId +
                             ", doctor " + doctorId + ", day " + date.ToString("yyyy-MM-dd") + ".", ex);
                return ServiceResult<ClinicDaySlots>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Session overload used by the desktop booking dialog. The clinic always
        /// comes from <see cref="Session.ClinicID"/>; the doctor defaults to the
        /// logged-in doctor.
        /// </summary>
        public static Task<ServiceResult<ClinicDaySlots>> GetSlotsAsync(
            DateTime date,
            int? doctorId = null)
        {
            if (!PermissionService.CurrentUserCan(Permission.AppointmentsView))
                return Task.FromResult(ServiceResult<ClinicDaySlots>.ErrorKey("msg.noPermission"));

            int clinicId = Session.ClinicID ?? 0;
            if (clinicId <= 0)
                return Task.FromResult(ServiceResult<ClinicDaySlots>.ErrorKey("appointments.noClinic"));

            int resolvedDoctorId = doctorId ?? Session.CurrentUser?.UserID ?? 0;
            if (resolvedDoctorId <= 0)
                return Task.FromResult(ServiceResult<ClinicDaySlots>.ErrorKey("appointments.validation.doctorRequired"));

            return GetSlotsAsync(clinicId, resolvedDoctorId, date);
        }

        // ------------------------------------------------------------------
        //  Smart default (nearest free day)
        // ------------------------------------------------------------------
        /// <summary>
        /// Returns the requested day and, when it cannot be used, the nearest next
        /// day with a free slot. The reason key explains the move:
        ///  - "slots.reasonDayOff"  : the requested day is a day off,
        ///  - "slots.reasonPast"    : the requested day is already over,
        ///  - "slots.reasonFull"    : every slot of the requested day is booked.
        /// </summary>
        public static async Task<ServiceResult<SlotSearchResult>> SuggestAsync(
            int clinicId,
            int doctorId,
            DateTime fromDate,
            int searchDays = DefaultSearchDays)
        {
            if (clinicId <= 0 || doctorId <= 0)
                return ServiceResult<SlotSearchResult>.ErrorKey("msg.invalidInput");

            int days = searchDays <= 0 ? DefaultSearchDays : Math.Min(searchDays, MaxSearchDays);

            try
            {
                int slotMinutes = await GetSlotMinutesAsync(clinicId).ConfigureAwait(false);
                List<ClinicScheduleShift> allShifts = await LoadScheduleAsync(clinicId).ConfigureAwait(false);

                ClinicDaySlots original = await BuildDayAsync(
                    clinicId, doctorId, fromDate.Date, slotMinutes, allShifts).ConfigureAwait(false);

                string? reason = null;

                if (original.IsDayOff)
                    reason = "slots.reasonDayOff";
                else if (!original.HasFreeSlot)
                    reason = original.BookedCount == 0 && original.PastCount > 0
                        ? "slots.reasonPast"
                        : "slots.reasonFull";

                if (reason == null)
                {
                    // The requested day is usable: no move, no message.
                    return ServiceResult<SlotSearchResult>.FromData(new SlotSearchResult
                    {
                        Original = original,
                        Suggested = original,
                        ReasonKey = null
                    });
                }

                for (int offset = 1; offset <= days; offset++)
                {
                    DateTime candidateDate = fromDate.Date.AddDays(offset);
                    ClinicDaySlots candidate = await BuildDayAsync(
                        clinicId, doctorId, candidateDate, slotMinutes, allShifts).ConfigureAwait(false);

                    if (!candidate.IsDayOff && candidate.HasFreeSlot)
                    {
                        return ServiceResult<SlotSearchResult>.FromData(new SlotSearchResult
                        {
                            Original = original,
                            Suggested = candidate,
                            ReasonKey = reason
                        });
                    }
                }

                return ServiceResult<SlotSearchResult>.FromData(new SlotSearchResult
                {
                    Original = original,
                    Suggested = null,
                    ReasonKey = reason
                });
            }
            catch (Exception ex)
            {
                Logger.Error("Could not suggest a free day for clinic " + clinicId +
                             ", doctor " + doctorId + ".", ex);
                return ServiceResult<SlotSearchResult>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Session overload of <see cref="SuggestAsync(int,int,DateTime,int)"/>.</summary>
        public static Task<ServiceResult<SlotSearchResult>> SuggestAsync(
            DateTime fromDate,
            int? doctorId = null,
            int searchDays = DefaultSearchDays)
        {
            if (!PermissionService.CurrentUserCan(Permission.AppointmentsView))
                return Task.FromResult(ServiceResult<SlotSearchResult>.ErrorKey("msg.noPermission"));

            int clinicId = Session.ClinicID ?? 0;
            if (clinicId <= 0)
                return Task.FromResult(ServiceResult<SlotSearchResult>.ErrorKey("appointments.noClinic"));

            int resolvedDoctorId = doctorId ?? Session.CurrentUser?.UserID ?? 0;
            if (resolvedDoctorId <= 0)
                return Task.FromResult(ServiceResult<SlotSearchResult>.ErrorKey("appointments.validation.doctorRequired"));

            return SuggestAsync(clinicId, resolvedDoctorId, fromDate, searchDays);
        }

        // ------------------------------------------------------------------
        //  Rules shared with the rest of the BLL
        // ------------------------------------------------------------------
        /// <summary>
        /// True when an appointment status occupies its slot. Cancelled and NoShow
        /// free the slot again; PendingConfirmation (future website) counts as
        /// booked because the time is reserved.
        /// </summary>
        public static bool BlocksSlot(string? status)
        {
            if (string.IsNullOrWhiteSpace(status)) return true;

            string value = status.Trim();

            if (string.Equals(value, AppointmentStatuses.Cancelled, StringComparison.OrdinalIgnoreCase) ||
                string.Equals(value, AppointmentStatuses.NoShow, StringComparison.OrdinalIgnoreCase))
                return false;

            return true;
        }

        /// <summary>
        /// True when an appointment of <paramref name="slotMinutes"/> starting at
        /// <paramref name="appointmentStart"/> overlaps the half-open slot
        /// [slotStart, slotEnd). Used by the BLL double-booking guard.
        /// </summary>
        public static bool Overlaps(
            DateTime appointmentStart,
            int slotMinutes,
            TimeSpan slotStart,
            TimeSpan slotEnd)
        {
            int minutes = slotMinutes <= 0 ? ClinicSettingsBLL.DefaultSlotMinutes : slotMinutes;
            TimeSpan otherStart = appointmentStart.TimeOfDay;
            TimeSpan otherEnd = otherStart.Add(TimeSpan.FromMinutes(minutes));

            return slotStart < otherEnd && slotEnd > otherStart;
        }

        /// <summary>
        /// Slot length of the clinic (5 - 120 minutes, default 15). Reads
        /// dbo.Clinics.SlotMinutes and clamps invalid stored values.
        /// </summary>
        public static async Task<int> GetSlotMinutesAsync(int clinicId)
        {
            if (clinicId <= 0) return ClinicSettingsBLL.DefaultSlotMinutes;

            try
            {
                Clinic? prices = await ClinicSettingsDAL.GetPricesAsync(clinicId).ConfigureAwait(false);
                if (prices == null) return ClinicSettingsBLL.DefaultSlotMinutes;

                return Math.Min(
                    ClinicSettingsBLL.MaxSlotMinutes,
                    Math.Max(ClinicSettingsBLL.MinSlotMinutes, prices.SlotMinutes));
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not read the slot length of clinic " + clinicId + ": " + ex.Message);
                return ClinicSettingsBLL.DefaultSlotMinutes;
            }
        }

        /// <summary>
        /// Shifts of one weekday. An empty list means a day off; a clinic without
        /// any row uses the legacy default 08:00 - 21:45 every day.
        /// </summary>
        public static async Task<ServiceResult<List<ClinicScheduleShift>>> GetDayShiftsAsync(
            int clinicId,
            DayOfWeek day)
        {
            if (clinicId <= 0)
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.invalidInput");

            try
            {
                List<ClinicScheduleShift> all = await LoadScheduleAsync(clinicId).ConfigureAwait(false);
                List<ClinicScheduleShift> shifts = all
                    .Where(s => s.DayOfWeek == (int)day && s.IsValid)
                    .OrderBy(s => s.ShiftNumber)
                    .ToList();

                return ServiceResult<List<ClinicScheduleShift>>.FromData(shifts);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the shifts of clinic " + clinicId + " for " + day + ".", ex);
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Internals
        // ------------------------------------------------------------------
        /// <summary>Stored schedule, or the legacy default when the clinic has no row.</summary>
        private static async Task<List<ClinicScheduleShift>> LoadScheduleAsync(int clinicId)
        {
            List<ClinicScheduleShift> shifts = await ClinicSettingsDAL
                .GetScheduleAsync(clinicId)
                .ConfigureAwait(false);

            if (shifts.Count == 0)
                shifts = ClinicSettingsBLL.CreateDefaultSchedule(clinicId);

            return shifts;
        }

        /// <summary>Builds one day from the already loaded schedule / slot length.</summary>
        private static async Task<ClinicDaySlots> BuildDayAsync(
            int clinicId,
            int doctorId,
            DateTime date,
            int slotMinutes,
            List<ClinicScheduleShift> allShifts)
        {
            var day = new ClinicDaySlots
            {
                ClinicID = clinicId,
                DoctorID = doctorId,
                Date = date.Date,
                SlotMinutes = slotMinutes
            };

            List<ClinicScheduleShift> shifts = allShifts
                .Where(s => s.DayOfWeek == (int)date.DayOfWeek && s.IsValid)
                .OrderBy(s => s.OpenTime)
                .ThenBy(s => s.ShiftNumber)
                .ToList();

            if (shifts.Count == 0)
            {
                day.IsDayOff = true;
                return day;
            }

            List<Appointment> appointments = await AppointmentDAL
                .GetDoctorDayAsync(clinicId, doctorId, date)
                .ConfigureAwait(false);

            TimeSpan step = TimeSpan.FromMinutes(slotMinutes);
            DateTime today = DateTime.Today;
            bool isPastDate = date.Date < today;
            bool isToday = date.Date == today;
            TimeSpan now = DateTime.Now.TimeOfDay;

            foreach (ClinicScheduleShift shift in shifts)
            {
                for (TimeSpan start = shift.OpenTime;
                     start.Add(step) <= shift.CloseTime;
                     start = start.Add(step))
                {
                    TimeSpan end = start.Add(step);

                    // Defensive: overlapping shifts in bad data must not duplicate a slot.
                    bool exists = false;
                    foreach (ClinicSlot existing in day.Slots)
                    {
                        if (existing.StartTime == start)
                        {
                            exists = true;
                            break;
                        }
                    }
                    if (exists) continue;

                    var slot = new ClinicSlot
                    {
                        ClinicID = clinicId,
                        DoctorID = doctorId,
                        Date = date.Date,
                        StartTime = start,
                        EndTime = end
                    };

                    Appointment? occupying = null;
                    foreach (Appointment appointment in appointments)
                    {
                        if (!BlocksSlot(appointment.Status)) continue;

                        if (Overlaps(appointment.AppointmentDate, slotMinutes, start, end))
                        {
                            occupying = appointment;
                            break;
                        }
                    }

                    if (occupying != null)
                    {
                        slot.Status = SlotStatus.Booked;
                        slot.AppointmentID = occupying.AppointmentID;
                        slot.PatientName = occupying.PatientName;
                        slot.AppointmentStatus = occupying.Status;
                    }
                    else if (isPastDate || (isToday && start <= now))
                    {
                        slot.Status = SlotStatus.Past;
                    }
                    else
                    {
                        slot.Status = SlotStatus.Free;
                    }

                    day.Slots.Add(slot);
                }
            }

            return day;
        }
    }
}
