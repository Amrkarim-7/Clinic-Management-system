using System;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Status values allowed by CK_Appointments_Status.
    /// </summary>
    public static class AppointmentStatuses
    {
        public const string Booked = "Booked";
        public const string CheckedIn = "CheckedIn";
        public const string Completed = "Completed";
        public const string Cancelled = "Cancelled";
        public const string NoShow = "NoShow";

        /// <summary>
        /// Reserved for the future public booking website: an appointment that
        /// waits for the clinic to confirm it. The desktop flows do not create or
        /// move this status yet; it is only accepted by the database and shown.
        /// </summary>
        public const string PendingConfirmation = "PendingConfirmation";

        public static readonly string[] All =
            { Booked, CheckedIn, Completed, Cancelled, NoShow, PendingConfirmation };

        /// <summary>Localization key of the status display name.</summary>
        public static string ToDisplayKey(string? status)
        {
            return status switch
            {
                Booked => "appointments.status.booked",
                CheckedIn => "appointments.status.checkedIn",
                Completed => "appointments.status.completed",
                Cancelled => "appointments.status.cancelled",
                NoShow => "appointments.status.noShow",
                PendingConfirmation => "appointments.status.pendingConfirmation",
                _ => "common.none"
            };
        }
    }

    /// <summary>
    /// Visit types allowed by CK_Appointments_VisitType.
    /// </summary>
    public static class VisitTypes
    {
        public const string New = "New";
        public const string FollowUp = "FollowUp";

        public static readonly string[] All = { New, FollowUp };

        public static string ToDisplayKey(string? visitType)
        {
            return visitType switch
            {
                New => "appointments.new",
                FollowUp => "appointments.followUp",
                _ => "common.none"
            };
        }
    }

    /// <summary>
    /// Represents one row of dbo.Appointments.
    /// </summary>
    public class Appointment
    {
        public int AppointmentID { get; set; }

        public int ClinicID { get; set; }

        public int PatientID { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? PatientName { get; set; }

        /// <summary>Filled by the join on Patients (not a column of dbo.Appointments).</summary>
        public string? PatientPhone { get; set; }

        public int DoctorID { get; set; }

        /// <summary>Filled by joins.</summary>
        public string? DoctorName { get; set; }

        public DateTime AppointmentDate { get; set; }

        /// <summary>One of <see cref="VisitTypes"/>.</summary>
        public string VisitType { get; set; } = VisitTypes.New;

        public string? ExamType { get; set; }

        /// <summary>One of <see cref="AppointmentStatuses"/>.</summary>
        public string Status { get; set; } = AppointmentStatuses.Booked;

        /// <summary>
        /// 'Internal' (desktop application) or 'Web' (future booking website).
        /// The database defaults to 'Internal'; existing flows never change it.
        /// </summary>
        public string Source { get; set; } = RecordSources.Internal;

        public string? Notes { get; set; }

        /// <summary>
        /// Payment status of the invoice linked to this appointment (join-only field,
        /// null = the visit has no invoice yet). Cancelled invoices are ignored, so
        /// the queue always shows the state of the active invoice.
        /// </summary>
        public string? InvoicePaymentStatus { get; set; }

        /// <summary>True when a (non-cancelled) invoice exists for this appointment.</summary>
        public bool HasInvoice => !string.IsNullOrWhiteSpace(InvoicePaymentStatus);

        /// <summary>Localization key of the payment state shown in the queue.</summary>
        public string InvoicePaymentStatusDisplayKey => HasInvoice
            ? InvoiceStatuses.ToDisplayKey(InvoicePaymentStatus)
            : "queue.noInvoice";

        public string StatusDisplayKey => AppointmentStatuses.ToDisplayKey(Status);

        public string VisitTypeDisplayKey => VisitTypes.ToDisplayKey(VisitType);

        /// <summary>True when the appointment is still waiting to be checked in.</summary>
        public bool IsBooked => string.Equals(Status, AppointmentStatuses.Booked, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the patient has arrived (checked in) and waits for the doctor.</summary>
        public bool IsCheckedIn => string.Equals(Status, AppointmentStatuses.CheckedIn, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the visit is finished.</summary>
        public bool IsCompleted => string.Equals(Status, AppointmentStatuses.Completed, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the appointment was cancelled.</summary>
        public bool IsCancelled => string.Equals(Status, AppointmentStatuses.Cancelled, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the patient did not show up.</summary>
        public bool IsNoShow => string.Equals(Status, AppointmentStatuses.NoShow, StringComparison.OrdinalIgnoreCase);

        /// <summary>
        /// True when the appointment comes from the public website and waits for
        /// the clinic to confirm it. Not produced by the desktop flows in this stage.
        /// </summary>
        public bool IsPendingConfirmation =>
            string.Equals(Status, AppointmentStatuses.PendingConfirmation, StringComparison.OrdinalIgnoreCase);

        /// <summary>True when the record was created through the public website.</summary>
        public bool IsWebSource =>
            string.Equals(RecordSources.Normalize(Source), RecordSources.Web, StringComparison.OrdinalIgnoreCase);

        /// <summary>Localization key of the record source label.</summary>
        public string SourceDisplayKey => RecordSources.ToDisplayKey(Source);

        /// <summary>
        /// Completed / cancelled appointments are final: their details cannot be
        /// edited any more (the BLL enforces this).
        /// </summary>
        public bool IsTerminal => IsCompleted || IsCancelled;

        public override string ToString() => $"{PatientName} - {AppointmentDate:yyyy-MM-dd HH:mm}";
    }
}
