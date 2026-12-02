using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Create invoice" dialog.
    ///
    ///  - the patient is picked with a name / phone search (or fixed when the
    ///    invoice is opened from an appointment),
    ///  - examination fee, discount, paid amount and payment method,
    ///  - total / remaining / payment status are recalculated live (the same
    ///    rule as dbo.usp_CreateInvoice),
    ///  - <see cref="InvoiceBLL"/> validates and creates the invoice, and is the
    ///    only place that knows the queue number (returned by the stored
    ///    procedure); the dialog never computes a number and never touches SQL.
    /// </summary>
    public sealed class InvoiceForm : Form
    {
        /// <summary>Localized entry of the patient search list.</summary>
        private sealed class PatientChoice
        {
            public Patient Patient { get; init; } = new Patient();

            public override string ToString()
            {
                string phone = string.IsNullOrWhiteSpace(Patient.Phone)
                    ? string.Empty
                    : " - " + Patient.Phone;

                return Patient.FullName + phone;
            }
        }

        /// <summary>Localized entry of the payment method combo box.</summary>
        private sealed class MethodChoice
        {
            public string Value { get; init; } = PaymentMethods.Cash;
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        // Row indexes of the body layout (0 / 1 are collapsed when the patient is fixed).
        private const int RowPatientSearch = 0;
        private const int RowPatientList = 1;

        private readonly Appointment? _appointment;
        private readonly bool _patientFixed;

        private Patient? _selectedPatient;
        private bool _busy;
        private bool _updatingCombos;
        private bool _updatingAmounts;
        private bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblPatient;
        private readonly Label _lblSelected;
        private readonly Label _lblAppointment;
        private readonly Label _lblExamFee;
        private readonly Label _lblDiscount;
        private readonly Label _lblTotal;
        private readonly Label _lblAmountPaid;
        private readonly Label _lblRemaining;
        private readonly Label _lblPaymentStatus;
        private readonly Label _lblPaymentMethod;
        private readonly Label _lblError;

        private readonly Label _lblTotalValue;
        private readonly Label _lblRemainingValue;
        private readonly Label _lblStatusValue;

        private readonly Label[] _fieldLabels;

        private readonly TextBox _txtPatientSearch;
        private readonly ListBox _lstPatients;
        private readonly NumericUpDown _numExamFee;
        private readonly NumericUpDown _numDiscount;
        private readonly NumericUpDown _numPaid;
        private readonly ComboBox _cboMethod;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;
        private readonly TableLayoutPanel _body;

        /// <summary>Debounce timer of the live patient search (350 ms).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        /// <summary>Guards the patient list against a stale (slower) search response.</summary>
        private int _searchVersion;

        /// <summary>Creates the dialog. A patient and / or an appointment can be preselected.</summary>
        public InvoiceForm(Patient? preselectedPatient = null, Appointment? appointment = null)
        {
            _appointment = appointment;
            _patientFixed = appointment != null;

            _selectedPatient = preselectedPatient;

            if (_patientFixed && _selectedPatient == null && appointment != null)
            {
                // The appointment already carries the patient name / phone (join).
                _selectedPatient = new Patient
                {
                    PatientID = appointment.PatientID,
                    FullName = appointment.PatientName ?? string.Empty,
                    Phone = appointment.PatientPhone
                };
            }

            Text = L.T("billing.createInvoice");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(780, 708);

            // ---------------- Header ----------------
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

            // ---------------- Field labels ----------------
            _lblPatient = CreateFieldLabel();
            _lblExamFee = CreateFieldLabel();
            _lblDiscount = CreateFieldLabel();
            _lblTotal = CreateFieldLabel();
            _lblAmountPaid = CreateFieldLabel();
            _lblRemaining = CreateFieldLabel();
            _lblPaymentStatus = CreateFieldLabel();
            _lblPaymentMethod = CreateFieldLabel();

            _fieldLabels = new[]
            {
                _lblPatient, _lblExamFee, _lblDiscount, _lblTotal,
                _lblAmountPaid, _lblRemaining, _lblPaymentStatus, _lblPaymentMethod
            };

            // ---------------- Patient picker ----------------
            // Live search: results update while typing (350 ms debounce), no button.
            _txtPatientSearch = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleTextBox(_txtPatientSearch);
            _txtPatientSearch.TextChanged += OnPatientSearchTextChanged;
            _txtPatientSearch.KeyDown += OnPatientSearchKeyDown;

            var searchRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = false,
                Margin = new Padding(0),
                BackColor = Color.Transparent
            };
            searchRow.Controls.Add(_txtPatientSearch);

            _lstPatients = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiStyle.DefaultFont,
                BackColor = UiStyle.White,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 2, 0, 6)
            };
            _lstPatients.SelectedIndexChanged += OnPatientSelected;

            _lblSelected = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                BackColor = UiStyle.MaroonSoft,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 0, 0, 6)
            };

            _lblAppointment = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 0, 6),
                Visible = _patientFixed
            };
            UiStyle.StyleHintLabel(_lblAppointment);
            _lblAppointment.AutoSize = false;
            _lblAppointment.Dock = DockStyle.Fill;

            // ---------------- Amounts ----------------
            _numExamFee = CreateMoneyInput();
            _numDiscount = CreateMoneyInput();
            _numPaid = CreateMoneyInput();

            _numExamFee.ValueChanged += OnAmountChanged;
            _numDiscount.ValueChanged += OnAmountChanged;
            _numPaid.ValueChanged += OnAmountChanged;

            _lblTotalValue = CreateValueLabel();
            _lblRemainingValue = CreateValueLabel();
            _lblStatusValue = CreateValueLabel();

            _cboMethod = new ComboBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            UiStyle.StyleTextBox(_cboMethod);
            _cboMethod.SelectedIndexChanged += (_, _) => UpdateSummary();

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

            // ---------------- Buttons ----------------
            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 130 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            // ---------------- Layout ----------------
            _body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 12,
                Padding = new Padding(24, 12, 24, 12),
                BackColor = UiStyle.White
            };

            _body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
            _body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // Body rows: search(40) list(140) selected(34) appointment(48)
            //             fee(40) discount(40) total(34) paid(40)
            //             remaining(34) status(34) method(40) error(36)
            int[] rowHeights = { 40, 140, 34, 48, 40, 40, 34, 40, 34, 34, 40, 36 };
            foreach (int height in rowHeights)
                _body.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

            _body.Controls.Add(_lblPatient, 0, 0);
            _body.Controls.Add(searchRow, 1, 0);

            _body.Controls.Add(_lstPatients, 0, 1);
            _body.SetColumnSpan(_lstPatients, 2);

            _body.Controls.Add(_lblSelected, 0, 2);
            _body.SetColumnSpan(_lblSelected, 2);

            _body.Controls.Add(_lblAppointment, 0, 3);
            _body.SetColumnSpan(_lblAppointment, 2);

            _body.Controls.Add(_lblExamFee, 0, 4);
            _body.Controls.Add(_numExamFee, 1, 4);

            _body.Controls.Add(_lblDiscount, 0, 5);
            _body.Controls.Add(_numDiscount, 1, 5);

            _body.Controls.Add(_lblTotal, 0, 6);
            _body.Controls.Add(_lblTotalValue, 1, 6);

            _body.Controls.Add(_lblAmountPaid, 0, 7);
            _body.Controls.Add(_numPaid, 1, 7);

            _body.Controls.Add(_lblRemaining, 0, 8);
            _body.Controls.Add(_lblRemainingValue, 1, 8);

            _body.Controls.Add(_lblPaymentStatus, 0, 9);
            _body.Controls.Add(_lblStatusValue, 1, 9);

            _body.Controls.Add(_lblPaymentMethod, 0, 10);
            _body.Controls.Add(_cboMethod, 1, 10);

            _body.Controls.Add(_lblError, 0, 11);
            _body.SetColumnSpan(_lblError, 2);

            Controls.Add(_body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // A fixed patient (invoice created from an appointment) needs no picker.
            if (_patientFixed)
            {
                _body.RowStyles[RowPatientSearch].Height = 0;
                _body.RowStyles[RowPatientList].Height = 0;
                _txtPatientSearch.Visible = false;
                _lstPatients.Visible = false;
                _lblPatient.Visible = false;
            }

            ApplyLanguage();
            UpdateSelectedPatientLabel();
            UpdateAppointmentLabel();
            OnAmountChanged(this, EventArgs.Empty);

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;

            // Debounced live search timer (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnPatientSearchTimerTick;
        }

        /// <summary>The invoice after a successful save.</summary>
        public Invoice? SavedInvoice { get; private set; }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            Localization.ApplyRtl(this);

            if (!_patientFixed)
                await RunSafeAsync(SearchPatientsAsync);

            await RunSafeAsync(LoadDefaultExamFeeAsync);

            _numExamFee.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _languageSubscribed)
            {
                Localization.LanguageChanged -= OnLanguageChanged;
                _languageSubscribed = false;
            }

            if (disposing)
            {
                _searchTimer.Stop();
                _searchTimer.Dispose();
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
            UpdateSelectedPatientLabel();
            UpdateAppointmentLabel();
            UpdateSummary();
        }

        // ------------------------------------------------------------------
        //  Data loading
        // ------------------------------------------------------------------
        /// <summary>
        /// Prefills the examination fee with the clinic default of the visit type
        /// (exam price / follow-up price). The amount stays editable and a value
        /// already typed by the user is never overwritten.
        /// </summary>
        private async System.Threading.Tasks.Task LoadDefaultExamFeeAsync()
        {
            if (_numExamFee.Value > 0m) return;

            ServiceResult<decimal?> result = await InvoiceBLL.GetDefaultExamFeeAsync(_appointment?.VisitType);
            if (!result.Success || !result.Data.HasValue) return;

            decimal value = result.Data.Value;
            if (value < _numExamFee.Minimum) value = _numExamFee.Minimum;
            if (value > _numExamFee.Maximum) value = _numExamFee.Maximum;

            _numExamFee.Value = value;
        }

        private async System.Threading.Tasks.Task SearchPatientsAsync()
        {
            // A newer keystroke invalidates the query that is still running.
            int version = ++_searchVersion;

            ServiceResult<List<Patient>> result = await InvoiceBLL.SearchPatientsAsync(_txtPatientSearch.Text);

            // The search text changed while this query ran: drop the result.
            if (version != _searchVersion) return;

            if (!result.Success)
            {
                _lblError.Text = result.Message;
                return;
            }

            _lstPatients.BeginUpdate();
            try
            {
                _lstPatients.Items.Clear();
                foreach (Patient patient in result.Data ?? new List<Patient>())
                    _lstPatients.Items.Add(new PatientChoice { Patient = patient });
            }
            finally
            {
                _lstPatients.EndUpdate();
            }

            if (_selectedPatient != null)
                SelectPatientInList(_selectedPatient.PatientID);
        }

        private void SelectPatientInList(int patientId)
        {
            for (int index = 0; index < _lstPatients.Items.Count; index++)
            {
                if (_lstPatients.Items[index] is PatientChoice choice &&
                    choice.Patient.PatientID == patientId)
                {
                    _lstPatients.SelectedIndex = index;
                    return;
                }
            }
        }

        private async System.Threading.Tasks.Task RunSafeAsync(Func<System.Threading.Tasks.Task> operation)
        {
            SetBusy(true);
            try
            {
                await operation();
            }
            catch (Exception ex)
            {
                Logger.Error("Invoice dialog operation failed.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (_selectedPatient == null || _selectedPatient.PatientID <= 0)
            {
                _lblError.Text = L.T("billing.validation.patientRequired");
                return;
            }

            var invoice = new Invoice
            {
                ClinicID = Session.ClinicID ?? 0,
                PatientID = _selectedPatient.PatientID,
                PatientName = _selectedPatient.FullName,
                AppointmentID = _appointment?.AppointmentID,
                ExamFee = _numExamFee.Value,
                Discount = _numDiscount.Value,
                AmountPaid = _numPaid.Value,
                PaymentMethod = SelectedMethod()
            };

            // Same validation as the BLL, shown inline before touching the database.
            ServiceResult validation = InvoiceBLL.Validate(invoice);
            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                return;
            }

            SetBusy(true);
            try
            {
                ServiceResult<Invoice> created = await InvoiceBLL.CreateAsync(invoice);
                if (!created.Success)
                {
                    _lblError.Text = created.Message;
                    return;
                }

                SavedInvoice = created.Data;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the invoice failed unexpectedly.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ------------------------------------------------------------------
        //  Events
        // ------------------------------------------------------------------
        private void OnPatientSelected(object? sender, EventArgs e)
        {
            if (_lstPatients.SelectedItem is not PatientChoice choice) return;

            _selectedPatient = choice.Patient;
            UpdateSelectedPatientLabel();
        }

        private async void OnPatientSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            await SearchPatientsSafeAsync();
        }

        /// <summary>Restarts the 350 ms debounce on every keystroke (no search button).</summary>
        private void OnPatientSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnPatientSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await SearchPatientsSafeAsync();
        }

        /// <summary>
        /// Live-search wrapper: unlike <see cref="RunSafeAsync"/> it does NOT toggle
        /// the busy state, because disabling the search box would steal the focus
        /// from the user while he is still typing.
        /// </summary>
        private async System.Threading.Tasks.Task SearchPatientsSafeAsync()
        {
            try
            {
                await SearchPatientsAsync();
            }
            catch (Exception ex)
            {
                Logger.Error("Invoice patient search failed.", ex);
                _lblError.Text = L.T("msg.error");
            }
        }

        private void OnAmountChanged(object? sender, EventArgs e)
        {
            if (_updatingAmounts) return;

            _updatingAmounts = true;
            try
            {
                // The discount can never exceed the fee and the paid amount the total.
                _numDiscount.Maximum = _numExamFee.Value;
                if (_numDiscount.Value > _numDiscount.Maximum)
                    _numDiscount.Value = _numDiscount.Maximum;

                decimal total = Math.Max(0m, _numExamFee.Value - _numDiscount.Value);
                _numPaid.Maximum = total;
                if (_numPaid.Value > _numPaid.Maximum)
                    _numPaid.Value = _numPaid.Maximum;
            }
            finally
            {
                _updatingAmounts = false;
            }

            UpdateSummary();
        }

        // ------------------------------------------------------------------
        //  Summary
        // ------------------------------------------------------------------
        private void UpdateSummary()
        {
            decimal fee = _numExamFee.Value;
            decimal discount = _numDiscount.Value;
            decimal paid = _numPaid.Value;

            decimal total = Math.Max(0m, fee - discount);
            decimal remaining = Math.Max(0m, total - paid);
            string status = InvoiceBLL.ComputeStatus(total, paid);

            _lblTotalValue.Text = Localization.FormatMoney(total);
            _lblRemainingValue.Text = Localization.FormatMoney(remaining);
            _lblStatusValue.Text = L.T(InvoiceStatuses.ToDisplayKey(status));

            _lblRemainingValue.ForeColor = remaining > 0 ? UiStyle.Danger : UiStyle.Success;

            _lblStatusValue.ForeColor = status switch
            {
                InvoiceStatuses.Paid => UiStyle.Success,
                InvoiceStatuses.Partial => UiStyle.Warning,
                InvoiceStatuses.Unpaid => UiStyle.Danger,
                _ => UiStyle.TextPrimary
            };
        }

        private void UpdateSelectedPatientLabel()
        {
            if (_lblSelected == null) return;

            if (_selectedPatient == null)
            {
                _lblSelected.Text = L.T("appointments.noPatientSelected");
                _lblSelected.ForeColor = UiStyle.TextMuted;
                _lblSelected.BackColor = UiStyle.Background;
                return;
            }

            string phone = string.IsNullOrWhiteSpace(_selectedPatient.Phone)
                ? string.Empty
                : " - " + _selectedPatient.Phone;

            _lblSelected.Text = L.T("appointments.selectedPatient", _selectedPatient.FullName + phone);
            _lblSelected.ForeColor = UiStyle.Maroon;
            _lblSelected.BackColor = UiStyle.MaroonSoft;
        }

        private void UpdateAppointmentLabel()
        {
            if (_appointment == null)
            {
                _lblAppointment.Text = string.Empty;
                return;
            }

            string when = Localization.FormatDateTime(_appointment.AppointmentDate);
            string doctor = string.IsNullOrWhiteSpace(_appointment.DoctorName)
                ? string.Empty
                : " - " + _appointment.DoctorName;

            // Stage 5B: a linked invoice is queued on the appointment date, not on
            // the day the receptionist creates it.
            string queueDate = Localization.FormatDate(_appointment.AppointmentDate.Date);

            _lblAppointment.Text =
                L.T("billing.appointmentHint", when + doctor) +
                Environment.NewLine +
                L.T("billing.queueFromAppointment", queueDate);
        }

        // ------------------------------------------------------------------
        //  Combos
        // ------------------------------------------------------------------
        private string SelectedMethod()
        {
            return _cboMethod.SelectedItem is MethodChoice choice
                ? choice.Value
                : PaymentMethods.Cash;
        }

        private void BuildMethodItems()
        {
            string selected = SelectedMethod();

            _updatingCombos = true;
            try
            {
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
            finally
            {
                _updatingCombos = false;
            }
        }

        // ------------------------------------------------------------------
        //  Busy / localization
        // ------------------------------------------------------------------
        private void SetBusy(bool busy)
        {
            _busy = busy;

            _txtPatientSearch.Enabled = !busy;
            _lstPatients.Enabled = !busy;
            _numExamFee.Enabled = !busy;
            _numDiscount.Enabled = !busy;
            _numPaid.Enabled = !busy;
            _cboMethod.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void ApplyLanguage()
        {
            Text = L.T("billing.createInvoice");
            _lblTitle.Text = Text;

            _lblPatient.Text = L.T("billing.patientName");
            _lblExamFee.Text = L.T("billing.examFee");
            _lblDiscount.Text = L.T("billing.discount");
            _lblTotal.Text = L.T("billing.total");
            _lblAmountPaid.Text = L.T("billing.amountPaid");
            _lblRemaining.Text = L.T("billing.remaining");
            _lblPaymentStatus.Text = L.T("billing.paymentStatus");
            _lblPaymentMethod.Text = L.T("billing.paymentMethod");

            _txtPatientSearch.PlaceholderText = L.T("appointments.searchPlaceholder");

            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in _fieldLabels)
                label.TextAlign = alignment;

            _lblSelected.TextAlign = alignment;
            _lblAppointment.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            _lblTotalValue.TextAlign = alignment;
            _lblRemainingValue.TextAlign = alignment;
            _lblStatusValue.TextAlign = alignment;

            if (!_updatingCombos)
                BuildMethodItems();

            UpdateAppointmentLabel();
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
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                BackColor = UiStyle.MaroonSoft,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 2, 0, 2)
            };
        }

        private static NumericUpDown CreateMoneyInput()
        {
            var input = new NumericUpDown
            {
                Dock = DockStyle.Fill,
                DecimalPlaces = 2,
                Minimum = 0m,
                Maximum = InvoiceBLL.MaxExamFee,
                Increment = 50m,
                ThousandsSeparator = true,
                TextAlign = HorizontalAlignment.Left,
                Margin = new Padding(0, 4, 0, 4)
            };

            UiStyle.StyleTextBox(input);
            return input;
        }
    }
}
