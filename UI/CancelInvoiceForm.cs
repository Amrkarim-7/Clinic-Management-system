using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Cancel invoice" dialog (Doctor, or Receptionist for invoices created today).
    ///
    /// A reason of at least <see cref="InvoiceBLL.MinCancelReasonLength"/> characters
    /// is mandatory and the user must confirm the cancellation with the invoice
    /// number, patient, amount and reason. The invoice is never deleted: it keeps
    /// its amounts and is marked as cancelled by <see cref="InvoiceBLL.CancelAsync"/>
    /// (which re-checks the permission, the clinic and the today-only rule and
    /// writes the audit entry with the cancelling user).
    /// </summary>
    public sealed class CancelInvoiceForm : Form
    {
        private readonly Invoice _invoice;
        private bool _busy;
        private bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblInvoice;
        private readonly Label _lblPatient;
        private readonly Label _lblTotal;
        private readonly Label _lblPaid;
        private readonly Label _lblReason;
        private readonly Label _lblHint;
        private readonly Label _lblError;

        private readonly Label _lblInvoiceValue;
        private readonly Label _lblPatientValue;
        private readonly Label _lblTotalValue;
        private readonly Label _lblPaidValue;

        private readonly Label[] _fieldLabels;

        private readonly TextBox _txtReason;
        private readonly Label _lblCounter;
        private readonly Button _btnSave;
        private readonly Button _btnClose;
        private readonly TableLayoutPanel _body;

        /// <summary>Creates the dialog for one invoice.</summary>
        public CancelInvoiceForm(Invoice invoice)
        {
            _invoice = invoice ?? throw new ArgumentNullException(nameof(invoice));

            Text = L.T("billing.cancelInvoice");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(680, 480);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 58,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = Text,
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblInvoice = CreateFieldLabel();
            _lblPatient = CreateFieldLabel();
            _lblTotal = CreateFieldLabel();
            _lblPaid = CreateFieldLabel();
            _lblReason = CreateFieldLabel();

            _fieldLabels = new[] { _lblInvoice, _lblPatient, _lblTotal, _lblPaid, _lblReason };

            _lblInvoiceValue = CreateValueLabel();
            _lblPatientValue = CreateValueLabel();
            _lblTotalValue = CreateValueLabel();
            _lblPaidValue = CreateValueLabel();

            _txtReason = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true,
                MaxLength = InvoiceBLL.MaxCancelReasonLength,
                Margin = new Padding(0, 2, 0, 2)
            };
            UiStyle.StyleTextBox(_txtReason);
            _txtReason.TextChanged += (_, _) => UpdateCounter();

            _lblCounter = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };
            UiStyle.StyleHintLabel(_lblCounter);
            _lblCounter.AutoSize = false;
            _lblCounter.Dock = DockStyle.Fill;

            _lblHint = new Label
            {
                Text = L.T("billing.cancelHint"),
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };
            UiStyle.StyleHintLabel(_lblHint);
            _lblHint.AutoSize = false;
            _lblHint.Dock = DockStyle.Fill;

            _lblError = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            _btnSave = new RoundedButton { Text = L.T("billing.cancelInvoice"), Width = 160 };
            UiStyle.StyleDangerButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnClose = new RoundedButton { Text = L.T("common.close"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnClose);
            _btnClose.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnClose);

            _body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 9,
                Padding = new Padding(24, 12, 24, 12),
                BackColor = UiStyle.White
            };

            _body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
            _body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            int[] rowHeights = { 38, 38, 38, 38, 38, 104, 24, 30, 32 };
            foreach (int height in rowHeights)
                _body.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

            _body.Controls.Add(_lblInvoice, 0, 0);
            _body.Controls.Add(_lblInvoiceValue, 1, 0);

            _body.Controls.Add(_lblPatient, 0, 1);
            _body.Controls.Add(_lblPatientValue, 1, 1);

            _body.Controls.Add(_lblTotal, 0, 2);
            _body.Controls.Add(_lblTotalValue, 1, 2);

            _body.Controls.Add(_lblPaid, 0, 3);
            _body.Controls.Add(_lblPaidValue, 1, 3);

            _body.Controls.Add(_lblReason, 0, 4);
            _body.Controls.Add(_lblHint, 1, 4);

            _body.Controls.Add(_txtReason, 0, 5);
            _body.SetColumnSpan(_txtReason, 2);

            _body.Controls.Add(_lblCounter, 0, 6);
            _body.SetColumnSpan(_lblCounter, 2);

            _body.Controls.Add(_lblError, 0, 7);
            _body.SetColumnSpan(_lblError, 2);

            Controls.Add(_body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnClose;

            ApplyLanguage();
            UpdateCounter();

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>True when the invoice was cancelled by this dialog.</summary>
        public bool Cancelled { get; private set; }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Localization.ApplyRtl(this);
            _txtReason.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _languageSubscribed)
            {
                Localization.LanguageChanged -= OnLanguageChanged;
                _languageSubscribed = false;
            }

            base.Dispose(disposing);
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* the dialog is closing */ }
                return;
            }

            ApplyLanguage();
            Localization.ApplyRtl(this);
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            string reason = (_txtReason.Text ?? string.Empty).Trim();

            if (reason.Length == 0)
            {
                _lblError.Text = L.T("billing.reasonRequired");
                _txtReason.Focus();
                return;
            }

            if (reason.Length < InvoiceBLL.MinCancelReasonLength)
            {
                _lblError.Text = L.T("billing.reasonTooShort", InvoiceBLL.MinCancelReasonLength);
                _txtReason.Focus();
                return;
            }

            // Final confirmation: the invoice, the patient, the amount and the
            // reason are shown again because a cancellation can never be undone.
            if (!ConfirmCancellation(reason))
                return;

            SetBusy(true);
            try
            {
                ServiceResult result = await InvoiceBLL.CancelAsync(_invoice.InvoiceID, reason);
                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                Cancelled = true;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Cancelling the invoice failed unexpectedly.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Localized yes / no confirmation with the cancellation details.</summary>
        private bool ConfirmCancellation(string reason)
        {
            string message = L.T(
                "billing.cancelConfirmDetails",
                _invoice.InvoiceID.ToString(Localization.FormatCulture),
                _invoice.PatientName ?? string.Empty,
                Localization.FormatMoney(_invoice.TotalAmount),
                reason);

            MessageBoxOptions options = L.IsRtl
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;

            return MessageBox.Show(
                this,
                message,
                L.T("billing.cancelDialogTitle"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2,
                options) == DialogResult.Yes;
        }

        // ------------------------------------------------------------------
        //  Busy / localization
        // ------------------------------------------------------------------
        private void SetBusy(bool busy)
        {
            _busy = busy;

            _txtReason.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnClose.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void UpdateCounter()
        {
            int length = _txtReason.Text?.Length ?? 0;
            _lblCounter.Text = length.ToString(Localization.FormatCulture) + " / " +
                               InvoiceBLL.MaxCancelReasonLength.ToString(Localization.FormatCulture);
        }

        private void ApplyLanguage()
        {
            Text = L.T("billing.cancelInvoice");
            _lblTitle.Text = Text;

            _lblInvoice.Text = L.T("billing.invoiceNumber");
            _lblPatient.Text = L.T("billing.patientName");
            _lblTotal.Text = L.T("billing.total");
            _lblPaid.Text = L.T("billing.paidAmount");
            _lblReason.Text = L.T("billing.cancelReason");

            _lblInvoiceValue.Text = _invoice.InvoiceID.ToString(Localization.FormatCulture) +
                                    " (" + L.T("billing.queueNumber") + ": " +
                                    _invoice.DailyQueueNumber.ToString(Localization.FormatCulture) + ")";
            _lblPatientValue.Text = _invoice.PatientName ?? string.Empty;
            _lblTotalValue.Text = Localization.FormatMoney(_invoice.TotalAmount);
            _lblPaidValue.Text = Localization.FormatMoney(_invoice.AmountPaid);

            _lblHint.Text = L.T("billing.cancelHint");
            if (!PermissionService.CurrentUserCan(Permission.BillingCancelAnyDate))
                _lblHint.Text += " " + L.T("billing.cancelTodayOnly");
            _btnSave.Text = L.T("billing.cancelInvoice");
            _btnClose.Text = L.T("common.close");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in _fieldLabels)
                label.TextAlign = alignment;

            _lblInvoiceValue.TextAlign = alignment;
            _lblPatientValue.TextAlign = alignment;
            _lblTotalValue.TextAlign = alignment;
            _lblPaidValue.TextAlign = alignment;
            _lblCounter.TextAlign = alignment;
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            Localization.ApplyRtl(this);
        }

        // ------------------------------------------------------------------
        //  Control factories
        // ------------------------------------------------------------------
        private static Label CreateFieldLabel()
        {
            var label = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 6, 0)
            };

            UiStyle.StyleFieldLabel(label);
            label.AutoSize = false;
            label.Dock = DockStyle.Fill;
            label.Font = UiStyle.BoldFont;
            return label;
        }

        private static Label CreateValueLabel()
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 2, 0, 2)
            };
        }
    }
}
