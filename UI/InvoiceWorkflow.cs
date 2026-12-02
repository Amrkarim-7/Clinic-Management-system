using System;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>Outcome of the invoice hook of the appointments / daily queue screens.</summary>
    public sealed class InvoiceHookResult
    {
        /// <summary>The invoice that was found or created (null when the user cancelled or it failed).</summary>
        public Invoice? Invoice { get; init; }

        /// <summary>True when a new invoice was created by this call.</summary>
        public bool Created { get; init; }

        /// <summary>True when the user closed the dialog without saving.</summary>
        public bool Cancelled { get; init; }

        /// <summary>True when the invoice could not be loaded / created (no dialog was shown).</summary>
        public bool Failed { get; init; }

        /// <summary>Localized message the caller can show (empty when there is nothing to say).</summary>
        public string Message { get; init; } = string.Empty;
    }

    /// <summary>
    /// Shared invoice hook of the appointments and daily queue screens.
    ///
    ///  - a visit is invoiced at most once: an existing (non-cancelled) invoice of
    ///    the appointment is returned instead of creating a second one,
    ///  - otherwise the <see cref="InvoiceForm"/> is opened with the patient and
    ///    the appointment preselected,
    ///  - <see cref="ShowPreviewAsync"/> loads the clinic header and opens the A4
    ///    or 80 mm preview (the user can print from the preview dialog).
    /// </summary>
    public static class InvoiceWorkflow
    {
        /// <summary>
        /// Finds the active invoice of the appointment or creates it. The caller
        /// shows the localized message of the result.
        /// </summary>
        public static async Task<InvoiceHookResult> EnsureInvoiceAsync(
            IWin32Window? owner,
            Appointment? appointment)
        {
            if (appointment == null || appointment.AppointmentID <= 0)
            {
                return new InvoiceHookResult
                {
                    Failed = true,
                    Message = L.T("msg.invalidInput")
                };
            }

            ServiceResult<Invoice> existing;

            try
            {
                existing = await InvoiceBLL.GetByAppointmentAsync(appointment.AppointmentID);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not check the invoice of appointment " + appointment.AppointmentID + ".", ex);
                return new InvoiceHookResult { Failed = true, Message = L.T("msg.error") };
            }

            if (existing.Success && existing.Data != null)
            {
                return new InvoiceHookResult
                {
                    Invoice = existing.Data,
                    Message = L.T("billing.invoiceExistsForAppointment",
                        existing.Data.InvoiceID, existing.Data.DailyQueueNumber)
                };
            }

            // A real load error (not "not found") is shown without opening the dialog.
            if (!string.Equals(existing.Message, L.T("msg.notFound"), StringComparison.Ordinal))
            {
                return new InvoiceHookResult { Failed = true, Message = existing.Message };
            }

            using var form = new InvoiceForm(null, appointment);

            if (form.ShowDialog(owner) != DialogResult.OK || form.SavedInvoice == null)
                return new InvoiceHookResult { Cancelled = true };

            return new InvoiceHookResult
            {
                Invoice = form.SavedInvoice,
                Created = true,
                Message = L.T("billing.saved", form.SavedInvoice.DailyQueueNumber)
            };
        }

        /// <summary>
        /// Shows the A4 (or 80 mm) preview of the invoice. Returns a localized
        /// error when the clinic header could not be loaded.
        /// </summary>
        public static async Task<ServiceResult> ShowPreviewAsync(
            Invoice? invoice,
            bool thermal,
            IWin32Window? owner)
        {
            if (invoice == null)
                return ServiceResult.FailKey("msg.invalidInput");

            try
            {
                ServiceResult<Clinic> clinic = await InvoiceBLL.GetClinicAsync();
                if (!clinic.Success || clinic.Data == null)
                    return ServiceResult.Fail(clinic.Message);

                if (thermal)
                    InvoicePrinter.PreviewThermal(invoice, clinic.Data, owner);
                else
                    InvoicePrinter.PreviewA4(invoice, clinic.Data, owner);

                return ServiceResult.Ok();
            }
            catch (Exception ex)
            {
                Logger.Error("Could not show the invoice preview of invoice " + invoice.InvoiceID + ".", ex);
                return ServiceResult.FailKey("msg.error");
            }
        }
    }
}
