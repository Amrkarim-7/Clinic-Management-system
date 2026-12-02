using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Appointments module (schedule + daily queue).
    ///
    ///  - the clinic always comes from <see cref="Session.ClinicID"/> (never from
    ///    the UI),
    ///  - validation: patient / doctor / date / visit type, realistic limits and
    ///    the "no double booking" rule (one doctor cannot have two active
    ///    appointments whose slots overlap, using dbo.Clinics.SlotMinutes),
    ///  - status transitions are explicit: Booked → CheckedIn / Cancelled / NoShow,
    ///    CheckedIn → Completed / Cancelled / NoShow, NoShow → Booked (correction),
    ///    Completed / Cancelled are final,
    ///  - every create / update / status change is written to the audit log,
    ///  - both roles use the module: Doctor and Receptionist have
    ///    AppointmentsView / AppointmentsManage / QueueView / QueueCheckIn.
    /// </summary>
    public static class AppointmentBLL
    {
        /// <summary>Rows per page of the schedule grid (server-side paging).</summary>
        public const int PageSize = 50;

        /// <summary>Maximum length of Appointments.ExamType.</summary>
        public const int MaxExamTypeLength = 100;

        /// <summary>Maximum length of the free-text notes (the column is NVARCHAR(MAX)).</summary>
        public const int MaxNotesLength = 2000;

        /// <summary>An appointment can be booked at most this many days ahead.</summary>
        public const int MaxFutureDays = 365;

        /// <summary>Step of the time picker of the appointment dialog (minutes).</summary>
        public const int SlotMinutes = 15;

        /// <summary>Number of patients returned by the quick patient search of the dialog.</summary>
        public const int PatientSearchTake = 20;

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one page of appointments with the optional filters.</summary>
        public static async Task<ServiceResult<PagedResult<Appointment>>> GetPageAsync(
            DateTime? date,
            int? doctorId,
            string? status,
            string? search,
            int pageNumber)
        {
            if (!PermissionService.CurrentUserCan(Permission.AppointmentsView))
                return ServiceResult<PagedResult<Appointment>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PagedResult<Appointment>>.ErrorKey("appointments.noClinic");

            try
            {
                string? statusFilter = IsValidStatus(status) ? CanonicalStatus(status!) : null;

                PagedResult<Appointment> page = await AppointmentDAL
                    .GetPageAsync(clinicId, date, doctorId, statusFilter, search, pageNumber, PageSize)
                    .ConfigureAwait(false);

                return ServiceResult<PagedResult<Appointment>>.FromData(page);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the appointments page.", ex);
                return ServiceResult<PagedResult<Appointment>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Today's appointments in time order (the daily queue screen).</summary>
        public static async Task<ServiceResult<List<Appointment>>> GetDailyQueueAsync(DateTime date, int? doctorId)
        {
            if (!PermissionService.CurrentUserCan(Permission.QueueView))
                return ServiceResult<List<Appointment>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<Appointment>>.ErrorKey("appointments.noClinic");

            try
            {
                List<Appointment> items = await AppointmentDAL
                    .GetQueueAsync(clinicId, date.Date, doctorId)
                    .ConfigureAwait(false);

                return ServiceResult<List<Appointment>>.FromData(items);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the daily queue.", ex);
                return ServiceResult<List<Appointment>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one appointment of the current clinic.</summary>
        public static async Task<ServiceResult<Appointment>> GetByIdAsync(int appointmentId)
        {
            if (!PermissionService.CurrentUserCan(Permission.AppointmentsView))
                return ServiceResult<Appointment>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Appointment>.ErrorKey("appointments.noClinic");

            try
            {
                Appointment? appointment = await AppointmentDAL
                    .GetByIdAsync(clinicId, appointmentId)
                    .ConfigureAwait(false);

                if (appointment == null)
                    return ServiceResult<Appointment>.ErrorKey("msg.notFound");

                return ServiceResult<Appointment>.FromData(appointment);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load appointment " + appointmentId + ".", ex);
                return ServiceResult<Appointment>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Active doctors of the current clinic (schedule + filters).</summary>
        public static async Task<ServiceResult<List<User>>> GetDoctorsAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.AppointmentsView))
                return ServiceResult<List<User>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<User>>.ErrorKey("appointments.noClinic");

            try
            {
                List<User> doctors = await UserDAL.GetDoctorsAsync(clinicId).ConfigureAwait(false);
                return ServiceResult<List<User>>.FromData(doctors);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the doctors of the clinic.", ex);
                return ServiceResult<List<User>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Quick patient picker of the appointment dialog: name / phone search,
        /// first <see cref="PatientSearchTake"/> matches of the current clinic.
        /// </summary>
        public static async Task<ServiceResult<List<Patient>>> SearchPatientsAsync(string? search)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientsView))
                return ServiceResult<List<Patient>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<Patient>>.ErrorKey("appointments.noClinic");

            try
            {
                PagedResult<Patient> page = await PatientDAL
                    .GetPageAsync(clinicId, search, 1, PatientSearchTake)
                    .ConfigureAwait(false);

                return ServiceResult<List<Patient>>.FromData(page.Items);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not search the patients for the appointment.", ex);
                return ServiceResult<List<Patient>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Create / update
        // ------------------------------------------------------------------
        /// <summary>Schedules a new appointment (always starts as Booked).</summary>
        public static async Task<ServiceResult<Appointment>> CreateAsync(Appointment appointment)
        {
            if (appointment == null) throw new ArgumentNullException(nameof(appointment));

            if (!PermissionService.CurrentUserCan(Permission.AppointmentsManage))
                return ServiceResult<Appointment>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Appointment>.ErrorKey("appointments.noClinic");

            ServiceResult validation = Validate(appointment);
            if (!validation.Success)
                return ServiceResult<Appointment>.Error(validation.Message);

            try
            {
                ServiceResult contextValidation = await ValidateContextAsync(clinicId, appointment)
                    .ConfigureAwait(false);
                if (!contextValidation.Success)
                    return ServiceResult<Appointment>.Error(contextValidation.Message);

                Normalize(appointment);
                appointment.ClinicID = clinicId;
                appointment.AppointmentID = 0;
                appointment.Status = AppointmentStatuses.Booked;

                bool slotTaken = await IsSlotTakenAsync(
                    clinicId, appointment.DoctorID, appointment.AppointmentDate, null)
                    .ConfigureAwait(false);

                if (slotTaken)
                    return ServiceResult<Appointment>.ErrorKey("appointments.duplicateSlot");

                int newId = await AppointmentDAL.InsertAsync(appointment).ConfigureAwait(false);
                appointment.AppointmentID = newId;

                // Read the row back so the joined names / the database values are used.
                Appointment? saved = await AppointmentDAL
                    .GetByIdAsync(clinicId, newId)
                    .ConfigureAwait(false);

                if (saved != null)
                    appointment = saved;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionAppointmentCreated,
                    "Appointment for '" + appointment.PatientName + "' with doctor '" +
                    appointment.DoctorName + "' at " +
                    appointment.AppointmentDate.ToString("yyyy-MM-dd HH:mm") +
                    " (ID " + appointment.AppointmentID + ").",
                    tableName: "Appointments",
                    recordId: appointment.AppointmentID,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult<Appointment>.FromData(appointment, L.T("appointments.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not create the appointment.", ex);
                return ServiceResult<Appointment>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Updates the scheduling fields of an existing appointment.</summary>
        public static async Task<ServiceResult> UpdateAsync(Appointment appointment)
        {
            if (appointment == null) throw new ArgumentNullException(nameof(appointment));

            if (!PermissionService.CurrentUserCan(Permission.AppointmentsManage))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("appointments.noClinic");

            try
            {
                Appointment? existing = await AppointmentDAL
                    .GetByIdAsync(clinicId, appointment.AppointmentID)
                    .ConfigureAwait(false);

                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                if (existing.IsTerminal)
                    return ServiceResult.FailKey("appointments.notEditable");

                // The original date is allowed (an old appointment can keep its day);
                // moving it to a past day is refused.
                ServiceResult validation = Validate(appointment, existing.AppointmentDate);
                if (!validation.Success)
                    return ServiceResult.Fail(validation.Message);

                ServiceResult contextValidation = await ValidateContextAsync(clinicId, appointment)
                    .ConfigureAwait(false);
                if (!contextValidation.Success)
                    return ServiceResult.Fail(contextValidation.Message);

                Normalize(appointment);
                appointment.ClinicID = clinicId;
                appointment.Status = existing.Status;   // status changes only through the status buttons

                bool slotTaken = await IsSlotTakenAsync(
                    clinicId, appointment.DoctorID, appointment.AppointmentDate, appointment.AppointmentID)
                    .ConfigureAwait(false);

                if (slotTaken)
                    return ServiceResult.FailKey("appointments.duplicateSlot");

                int affected = await AppointmentDAL.UpdateAsync(appointment).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionAppointmentUpdated,
                    "Appointment (ID " + appointment.AppointmentID + ") updated: " +
                    appointment.AppointmentDate.ToString("yyyy-MM-dd HH:mm") + ".",
                    tableName: "Appointments",
                    recordId: appointment.AppointmentID,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("appointments.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not update appointment " + appointment.AppointmentID + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Status changes
        // ------------------------------------------------------------------
        /// <summary>
        /// Changes the status through the allowed transitions (check-in, complete,
        /// no-show, cancel, re-book a no-show). Returns a localized message.
        /// </summary>
        public static async Task<ServiceResult> ChangeStatusAsync(int appointmentId, string status)
        {
            if (!PermissionService.CurrentUserCan(Permission.AppointmentsManage))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("appointments.noClinic");

            return await ChangeStatusCoreAsync(clinicId, appointmentId, status).ConfigureAwait(false);
        }

        /// <summary>
        /// Check-in of the daily queue: marks the patient as arrived. Requires
        /// <see cref="Permission.QueueCheckIn"/>.
        /// </summary>
        public static async Task<ServiceResult> CheckInAsync(int appointmentId)
        {
            if (!PermissionService.CurrentUserCan(Permission.QueueCheckIn))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("appointments.noClinic");

            return await ChangeStatusCoreAsync(clinicId, appointmentId, AppointmentStatuses.CheckedIn)
                .ConfigureAwait(false);
        }

        /// <summary>Shared status update: validation, transition check, audit log.</summary>
        private static async Task<ServiceResult> ChangeStatusCoreAsync(
            int clinicId,
            int appointmentId,
            string status)
        {
            if (!IsValidStatus(status))
                return ServiceResult.FailKey("appointments.validation.invalidStatus");

            try
            {
                Appointment? existing = await AppointmentDAL
                    .GetByIdAsync(clinicId, appointmentId)
                    .ConfigureAwait(false);

                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                string target = CanonicalStatus(status);

                if (!CanTransition(existing.Status, target))
                    return ServiceResult.FailKey("appointments.invalidTransition");

                int affected = await AppointmentDAL
                    .UpdateStatusAsync(clinicId, appointmentId, target)
                    .ConfigureAwait(false);

                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionAppointmentStatusChanged,
                    "Appointment (ID " + appointmentId + ") status " + existing.Status + " -> " + target + ".",
                    tableName: "Appointments",
                    recordId: appointmentId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T(StatusMessageKey(target)));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not change the status of appointment " + appointmentId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation / rules
        // ------------------------------------------------------------------
        /// <summary>
        /// Validates the appointment fields (localized messages). Used by the
        /// dialog before saving and again by Create / Update.
        /// <paramref name="originalDate"/> is the stored date when editing: an
        /// appointment that is already in the past may keep its day.
        /// </summary>
        public static ServiceResult Validate(Appointment appointment, DateTime? originalDate = null)
        {
            if (appointment == null) return ServiceResult.FailKey("msg.invalidInput");

            if (appointment.PatientID <= 0)
                return ServiceResult.FailKey("appointments.validation.patientRequired");

            if (appointment.DoctorID <= 0)
                return ServiceResult.FailKey("appointments.validation.doctorRequired");

            if (appointment.AppointmentDate == default)
                return ServiceResult.FailKey("appointments.validation.dateRequired");

            DateTime date = appointment.AppointmentDate.Date;

            if (date < DateTime.Today &&
                (originalDate == null || originalDate.Value.Date != date))
            {
                return ServiceResult.FailKey("appointments.validation.pastDate");
            }

            if (date > DateTime.Today.AddDays(MaxFutureDays))
                return ServiceResult.Fail(L.T("appointments.validation.dateTooFar", MaxFutureDays));

            if (!IsValidVisitType(appointment.VisitType))
                return ServiceResult.FailKey("appointments.validation.visitTypeRequired");

            if (!string.IsNullOrWhiteSpace(appointment.ExamType) &&
                appointment.ExamType.Trim().Length > MaxExamTypeLength)
            {
                return ServiceResult.Fail(L.T("validation.maxLength", MaxExamTypeLength));
            }

            if (!string.IsNullOrWhiteSpace(appointment.Notes) &&
                appointment.Notes.Trim().Length > MaxNotesLength)
            {
                return ServiceResult.Fail(L.T("validation.maxLength", MaxNotesLength));
            }

            return ServiceResult.Ok();
        }

        /// <summary>
        /// Double-booking guard. The doctor cannot have two active appointments
        /// whose slot intervals overlap. The slot length comes from
        /// dbo.Clinics.SlotMinutes, so a 30-minute clinic blocks 10:00 and 10:15
        /// for the same appointment, and Cancelled / NoShow appointments never
        /// block a slot.
        /// </summary>
        private static async Task<bool> IsSlotTakenAsync(
            int clinicId,
            int doctorId,
            DateTime appointmentDate,
            int? excludeAppointmentId)
        {
            int slotMinutes = await SlotService.GetSlotMinutesAsync(clinicId).ConfigureAwait(false);
            List<Appointment> day = await AppointmentDAL
                .GetDoctorDayAsync(clinicId, doctorId, appointmentDate.Date)
                .ConfigureAwait(false);

            TimeSpan start = appointmentDate.TimeOfDay;
            TimeSpan end = start.Add(TimeSpan.FromMinutes(slotMinutes));

            foreach (Appointment existing in day)
            {
                if (!SlotService.BlocksSlot(existing.Status)) continue;

                if (excludeAppointmentId.HasValue &&
                    existing.AppointmentID == excludeAppointmentId.Value)
                    continue;

                if (SlotService.Overlaps(existing.AppointmentDate, slotMinutes, start, end))
                    return true;
            }

            return false;
        }

        /// <summary>Checks that the patient and the doctor belong to the clinic.</summary>
        private static async Task<ServiceResult> ValidateContextAsync(int clinicId, Appointment appointment)
        {
            Patient? patient = await PatientDAL
                .GetByIdAsync(clinicId, appointment.PatientID)
                .ConfigureAwait(false);

            if (patient == null)
                return ServiceResult.FailKey("appointments.validation.patientNotFound");

            User? doctor = await UserDAL
                .GetByIdAsync(appointment.DoctorID)
                .ConfigureAwait(false);

            bool doctorOk = doctor != null &&
                            doctor.IsDoctor &&
                            doctor.IsActive &&
                            doctor.ClinicID.HasValue &&
                            doctor.ClinicID.Value == clinicId;

            if (!doctorOk)
                return ServiceResult.FailKey("appointments.validation.doctorInvalid");

            return ServiceResult.Ok();
        }

        /// <summary>True when the status is one of the five values of the CHECK constraint.</summary>
        public static bool IsValidStatus(string? status)
        {
            if (string.IsNullOrWhiteSpace(status)) return false;

            foreach (string allowed in AppointmentStatuses.All)
            {
                if (string.Equals(allowed, status.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>Canonical spelling of a status value ("checkedin" → "CheckedIn").</summary>
        public static string CanonicalStatus(string status)
        {
            if (string.IsNullOrWhiteSpace(status)) return AppointmentStatuses.Booked;

            foreach (string allowed in AppointmentStatuses.All)
            {
                if (string.Equals(allowed, status.Trim(), StringComparison.OrdinalIgnoreCase))
                    return allowed;
            }

            return AppointmentStatuses.Booked;
        }

        /// <summary>True when the visit type is New or FollowUp.</summary>
        public static bool IsValidVisitType(string? visitType)
        {
            if (string.IsNullOrWhiteSpace(visitType)) return false;

            foreach (string allowed in VisitTypes.All)
            {
                if (string.Equals(allowed, visitType.Trim(), StringComparison.OrdinalIgnoreCase))
                    return true;
            }

            return false;
        }

        /// <summary>
        /// Allowed status transitions:
        ///   Booked    → CheckedIn, Cancelled, NoShow
        ///   CheckedIn → Completed, Cancelled, NoShow
        ///   NoShow    → Booked (correcting a mistake)
        ///   Completed / Cancelled → none (final).
        /// </summary>
        public static bool CanTransition(string? fromStatus, string? toStatus)
        {
            if (!IsValidStatus(fromStatus) || !IsValidStatus(toStatus))
                return false;

            string from = CanonicalStatus(fromStatus!);
            string to = CanonicalStatus(toStatus!);
            if (string.Equals(from, to, StringComparison.Ordinal)) return false;

            switch (from)
            {
                case AppointmentStatuses.Booked:
                    return to == AppointmentStatuses.CheckedIn ||
                           to == AppointmentStatuses.Cancelled ||
                           to == AppointmentStatuses.NoShow;

                case AppointmentStatuses.CheckedIn:
                    return to == AppointmentStatuses.Completed ||
                           to == AppointmentStatuses.Cancelled ||
                           to == AppointmentStatuses.NoShow;

                case AppointmentStatuses.NoShow:
                    return to == AppointmentStatuses.Booked;

                default:
                    return false;
            }
        }

        /// <summary>Statuses reachable from the current status (in display order).</summary>
        public static IReadOnlyList<string> GetAllowedStatuses(string? fromStatus)
        {
            var allowed = new List<string>();
            foreach (string status in AppointmentStatuses.All)
            {
                if (CanTransition(fromStatus, status))
                    allowed.Add(status);
            }
            return allowed;
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Localized success message of a status change.</summary>
        private static string StatusMessageKey(string status)
        {
            return status switch
            {
                AppointmentStatuses.CheckedIn => "appointments.checkInSuccess",
                AppointmentStatuses.Completed => "appointments.completedSuccess",
                AppointmentStatuses.Cancelled => "appointments.cancelled",
                AppointmentStatuses.NoShow => "appointments.noShowSuccess",
                _ => "appointments.statusChanged"
            };
        }

        /// <summary>Clinic of the current session (false for a SuperAdmin).</summary>
        private static bool TryGetClinicId(out int clinicId)
        {
            clinicId = Session.ClinicID ?? 0;
            return clinicId > 0;
        }

        /// <summary>Trims the text fields and converts empty optional text to NULL.</summary>
        private static void Normalize(Appointment appointment)
        {
            appointment.VisitType = CanonicalVisitType(appointment.VisitType);
            appointment.ExamType = CleanOptional(appointment.ExamType);
            appointment.Notes = CleanOptional(appointment.Notes);

            // The column is DATETIME2(0): drop the seconds so two bookings at the
            // same minute really are the same slot.
            DateTime date = appointment.AppointmentDate;
            appointment.AppointmentDate = new DateTime(
                date.Year, date.Month, date.Day, date.Hour, date.Minute, 0, DateTimeKind.Unspecified);
        }

        private static string CanonicalVisitType(string? visitType)
        {
            return string.Equals(visitType, VisitTypes.FollowUp, StringComparison.OrdinalIgnoreCase)
                ? VisitTypes.FollowUp
                : VisitTypes.New;
        }

        private static string? CleanOptional(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim();
        }
    }
}
