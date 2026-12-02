using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Pay remaining balance" dialog.
    ///
    /// The invoice is shown read-only (total, already paid, remaining); the user
    /// enters the additional payment and the payment method. The amount can
    /// never exceed the remaining balance — the input is capped here and
    /// <see cref="InvoiceBLL.CollectPaymentAsync"/> checks it again (the UPDATE
    /// statement enforces it a third time, so concurrent payments cannot
    /// overpay an invoice).
    /// </summary>
    public sealed class PaymentForm : Form
    {
        /// <summary>Localized entry of the payment method combo box.</summary>
        private sealed class MethodChoice
        {
            public string Value { get; init; } = PaymentMethods.Cash;
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        private readonly Invoice _invoice;
        private readonly bool _payable;

        private bool _busy;
        private bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblInvoice;
        private readonly Label _lblQueue;
        private readonly Label _lblPatient;
        private readonly Label _lblTotal;
        private readonly Label _lblPaid;
        private readonly Label _lblRemaining;
        private readonly Label _lblAmount;
        private readonly Label _lblMethod;
        private readonly Label _lblError;

        private readonly Label _lblInvoiceValue;
        private readonly Label _lblQueueValue;
        private readonly Label _lblPatientValue;
        private readonly Label _lblTotalValue;
        private readonly Label _lblPaidValue;
        private readonly Label _lblRemainingValue;

        private readonly Label[] _fieldLabels;

        private readonly NumericUpDown _numAmount;
        private readonly ComboBox _cboMethod;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;
        private readonly Label _lblHint;

        /// <summary>Creates the dialog for one invoice.</summary>
        public PaymentForm(Invoice invoice)
        {
            _invoice = invoice ?? throw new ArgumentNullException(nameof(invoice));
            _payable = InvoiceBLL.CanCollect(invoice.PaymentStatus) && invoice.Remaining > 0;

            Text = L.T("billing.payTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(680, 560);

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
            _lblQueue = CreateFieldLabel();
            _lblPatient = CreateFieldLabel();
            _lblTotal = CreateFieldLabel();
            _lblPaid = CreateFieldLabel();
            _lblRemaining = CreateFieldLabel();
            _lblAmount = CreateFieldLabel();
            _lblMethod = CreateFieldLabel();

            _fieldLabels = new[]
            {
                _lblInvoice, _lblQueue, _lblPatient, _lblTotal,
                _lblPaid, _lblRemaining, _lblAmount, _lblMethod
            };

            _lblInvoiceValue = CreateValueLabel();
            _lblQueueValue = CreateValueLabel();
            _lblPatientValue = CreateValueLabel();
            _lblTotalValue = CreateValueLabel();
            _lblPaidValue = CreateValueLabel();
            _lblRemainingValue = CreateValueLabel();
            _lblRemainingValue.ForeColor = UiStyle.Danger;

            _numAmount = new NumericUpDown
            {
                Dock = DockStyle.Fill,
                DecimalPlaces = 2,
                Minimum = 0m,
                Maximum = Math.Max(0m, invoice.Remaining),
                Value = Math.Max(0m, invoice.Remaining),
                Increment = 50m,
                ThousandsSeparator = true,
                TextAlign = HorizontalAlignment.Left,
                Margin = new Padding(0, 4, 0, 4)
            };
            UiStyle.StyleTextBox(_numAmount);

            _cboMethod = new ComboBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            UiStyle.StyleTextBox(_cboMethod);

            _lblHint = new Label
            {
                Text = string.Empty,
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

            _btnSave = new RoundedButton { Text = L.T("billing.payRemaining"), Width = 150 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 10,
                Padding = new Padding(24, 12, 24, 12),
                BackColor = UiStyle.White
            };

            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            int[] rowHeights = { 38, 38, 38, 38, 38, 38, 42, 42, 30, 32 };
            foreach (int height in rowHeights)
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

            AddRow(body, _lblInvoice, _lblInvoiceValue, 0);
            AddRow(body, _lblQueue, _lblQueueValue, 1);
            AddRow(body, _lblPatient, _lblPatientValue, 2);
            AddRow(body, _lblTotal, _lblTotalValue, 3);
            AddRow(body, _lblPaid, _lblPaidValue, 4);
            AddRow(body, _lblRemaining, _lblRemainingValue, 5);
            AddRow(body, _lblAmount, _numAmount, 6);
            AddRow(body, _lblMethod, _cboMethod, 7);

            body.Controls.Add(_lblHint, 0, 8);
            body.SetColumnSpan(_lblHint, 2);

            body.Controls.Add(_lblError, 0, 9);
            body.SetColumnSpan(_lblError, 2);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            if (!_payable)
            {
                _numAmount.Enabled = false;
                _cboMethod.Enabled = false;
                _btnSave.Enabled = false;
            }

            ApplyLanguage();

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>The invoice read back after the payment (null when nothing was saved).</summary>
        public Invoice? SavedInvoice { get; private set; }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Localization.ApplyRtl(this);
            _numAmount.Focus();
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
            if (_busy || !_payable) return;

            _lblError.Text = string.Empty;

            decimal amount = _numAmount.Value;
            if (amount <= 0)
            {
                _lblError.Text = L.T("billing.validation.amountRequired");
                return;
            }

            if (amount > _invoice.Remaining)
            {
                _lblError.Text = L.T("billing.validation.amountExceedsRemaining",
                    Localization.FormatMoney(_invoice.Remaining));
                return;
            }

            SetBusy(true);
            try
            {
                ServiceResult result = await InvoiceBLL.CollectPaymentAsync(
                    _invoice.InvoiceID,
                    amount,
                    SelectedMethod());

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                // Read the invoice back so the caller shows the new amounts.
                ServiceResult<Invoice> reloaded = await InvoiceBLL.GetByIdAsync(_invoice.InvoiceID);
                SavedInvoice = reloaded.Success ? reloaded.Data : null;

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Recording the payment failed unexpectedly.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ------------------------------------------------------------------
        //  Combos / busy / localization
        // ------------------------------------------------------------------
        private string SelectedMethod()
        {
            return _cboMethod.SelectedItem is MethodChoice choice
                ? choice.Value
                : _invoice.PaymentMethod;
        }

        private void BuildMethodItems()
        {
            string selected = SelectedMethod();

            _cboMethod.Items.Clear();
            foreach (string method in PaymentMethods.All)
            {
                _cboMethod.Items.Add(new MethodChoice
                {
                    Value = method,
                    Display = L.T(PaymentMethods.ToDisplayKey(method))
                });
            }

            int index = 0;
            for (int i = 0; i < _cboMethod.Items.Count; i++)
            {
                if (_cboMethod.Items[i] is MethodChoice choice &&
                    string.Equals(choice.Value, selected, StringComparison.Ordinal))
                {
                    index = i;
                    break;
                }
            }

            if (_cboMethod.Items.Count > 0)
                _cboMethod.SelectedIndex = index;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;

            _numAmount.Enabled = !busy && _payable;
            _cboMethod.Enabled = !busy && _payable;
            _btnSave.Enabled = !busy && _payable;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void ApplyLanguage()
        {
            Text = L.T("billing.payTitle");
            _lblTitle.Text = Text;

            _lblInvoice.Text = L.T("billing.invoiceNumber");
            _lblQueue.Text = L.T("billing.queueNumber");
            _lblPatient.Text = L.T("billing.patientName");
            _lblTotal.Text = L.T("billing.total");
            _lblPaid.Text = L.T("billing.paidAmount");
            _lblRemaining.Text = L.T("billing.remaining");
            _lblAmount.Text = L.T("billing.amountToPay");
            _lblMethod.Text = L.T("billing.paymentMethod");

            _lblInvoiceValue.Text = _invoice.InvoiceID.ToString(Localization.FormatCulture);
            _lblQueueValue.Text = _invoice.DailyQueueNumber.ToString(Localization.FormatCulture);
            _lblPatientValue.Text = _invoice.PatientName ?? string.Empty;
            _lblTotalValue.Text = Localization.FormatMoney(_invoice.TotalAmount);
            _lblPaidValue.Text = Localization.FormatMoney(_invoice.AmountPaid);
            _lblRemainingValue.Text = Localization.FormatMoney(_invoice.Remaining);

            _lblHint.Text = _payable
                ? L.T("billing.extraPayment")
                : L.T(_invoice.IsCancelled ? "billing.cannotPayCancelled" : "billing.alreadyPaid");

            _btnSave.Text = L.T("billing.payRemaining");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in _fieldLabels)
                label.TextAlign = alignment;

            foreach (Label label in new[]
                     {
                         _lblInvoiceValue, _lblQueueValue, _lblPatientValue,
                         _lblTotalValue, _lblPaidValue, _lblRemainingValue
                     })
            {
                label.TextAlign = alignment;
            }

            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            BuildMethodItems();
            Localization.ApplyRtl(this);
        }

        // ------------------------------------------------------------------
        //  Control factories
        // ------------------------------------------------------------------
        private static void AddRow(TableLayoutPanel body, Label label, Control value, int row)
        {
            body.Controls.Add(label, 0, row);
            body.Controls.Add(value, 1, row);
        }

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
