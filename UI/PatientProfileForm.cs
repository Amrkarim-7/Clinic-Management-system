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
    /// Read-only patient profile.
    ///
    /// Shows the basic / medical information of the patient and four summaries:
    /// visits, prescriptions, files and invoices.
    /// Prescription and file details are only loaded when the role is allowed to
    /// see them (a Receptionist sees an explanatory message instead).
    /// </summary>
    public sealed class PatientProfileForm : Form
    {
        private readonly Patient _patient;

        private readonly Label _lblTitle;
        private readonly Label _lblStatus;
        private readonly Button _btnClose;

        private readonly TableLayoutPanel _summary;
        private readonly Label _lblNameValue;
        private readonly Label _lblAgeValue;
        private readonly Label _lblGenderValue;
        private readonly Label _lblPhoneValue;
        private readonly Label _lblDobValue;
        private readonly Label _lblAddressValue;
        private readonly Label _lblHeightValue;
        private readonly Label _lblWeightValue;
        private readonly Label _lblBmiValue;
        private readonly Label _lblCreatedValue;
        private readonly Label _lblChronicValue;
        private readonly Label _lblAllergiesValue;

        private readonly TabControl _tabs;
        private readonly TabPage _tabVisits;
        private readonly TabPage _tabPrescriptions;
        private readonly TabPage _tabFiles;
        private readonly TabPage _tabInvoices;

        private readonly DataGridView _gridVisits;
        private readonly DataGridView _gridPrescriptions;
        private readonly DataGridView _gridFiles;
        private readonly DataGridView _gridInvoices;

        private readonly Label _lblPrescriptionsHidden;
        private readonly Label _lblFilesHidden;

        /// <summary>Files tab: the same panel as the Patient Files module (null without the permission).</summary>
        private readonly PatientFilesPanel? _filesPanel;

        private readonly DataGridViewTextBoxColumn _colVisitDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitDoctor = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitExam = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitStatus = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitNotes = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _colRxDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colRxDoctor = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colRxDiagnosis = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colRxNotes = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _colFileDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colFileName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colFileType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colFileDescription = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colFileUploadedBy = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _colInvoiceDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceNumber = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceQueue = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceTotal = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoicePaid = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceRemaining = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceStatus = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceMethod = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceCreatedBy = new DataGridViewTextBoxColumn();

        private readonly bool _canSeePrescriptions;
        private readonly bool _canSeeFiles;

        public PatientProfileForm(Patient patient)
        {
            _patient = patient ?? throw new ArgumentNullException(nameof(patient));

            _canSeePrescriptions = PermissionService.CurrentUserCan(Permission.PrescriptionsView);
            _canSeeFiles = PermissionService.CurrentUserCan(Permission.PatientFilesView);

            Text = L.T("patients.profileTitle", _patient.FullName);
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.Background;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(980, 720);
            MinimumSize = new Size(900, 640);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 62,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T("patients.profileTitle", _patient.FullName),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            // ---------------- Summary ----------------
            _summary = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                Height = 224,
                ColumnCount = 4,
                RowCount = 7,
                Padding = new Padding(16, 10, 16, 10),
                BackColor = UiStyle.White
            };
            _summary.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            _summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            _summary.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 120F));
            _summary.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 50F));
            for (int row = 0; row < 7; row++)
                _summary.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));

            _lblNameValue = CreateValueLabel();
            _lblAgeValue = CreateValueLabel();
            _lblGenderValue = CreateValueLabel();
            _lblPhoneValue = CreateValueLabel();
            _lblDobValue = CreateValueLabel();
            _lblAddressValue = CreateValueLabel();
            _lblHeightValue = CreateValueLabel();
            _lblWeightValue = CreateValueLabel();
            _lblBmiValue = CreateValueLabel();
            _lblCreatedValue = CreateValueLabel();
            _lblChronicValue = CreateValueLabel();
            _lblAllergiesValue = CreateValueLabel();

            _summary.Controls.Add(CreateCaption("patients.fullName"), 0, 0);
            _summary.Controls.Add(_lblNameValue, 1, 0);
            _summary.Controls.Add(CreateCaption("patients.age"), 2, 0);
            _summary.Controls.Add(_lblAgeValue, 3, 0);

            _summary.Controls.Add(CreateCaption("patients.gender"), 0, 1);
            _summary.Controls.Add(_lblGenderValue, 1, 1);
            _summary.Controls.Add(CreateCaption("patients.phone"), 2, 1);
            _summary.Controls.Add(_lblPhoneValue, 3, 1);

            _summary.Controls.Add(CreateCaption("patients.dateOfBirth"), 0, 2);
            _summary.Controls.Add(_lblDobValue, 1, 2);
            _summary.Controls.Add(CreateCaption("patients.address"), 2, 2);
            _summary.Controls.Add(_lblAddressValue, 3, 2);

            _summary.Controls.Add(CreateCaption("patients.height"), 0, 3);
            _summary.Controls.Add(_lblHeightValue, 1, 3);
            _summary.Controls.Add(CreateCaption("patients.weight"), 2, 3);
            _summary.Controls.Add(_lblWeightValue, 3, 3);

            _summary.Controls.Add(CreateCaption("patients.bmi"), 0, 4);
            _summary.Controls.Add(_lblBmiValue, 1, 4);
            _summary.Controls.Add(CreateCaption("patients.createdDate"), 2, 4);
            _summary.Controls.Add(_lblCreatedValue, 3, 4);

            _summary.Controls.Add(CreateCaption("patients.chronicDiseases"), 0, 5);
            _summary.Controls.Add(_lblChronicValue, 1, 5);
            _summary.SetColumnSpan(_lblChronicValue, 3);

            _summary.Controls.Add(CreateCaption("patients.allergies"), 0, 6);
            _summary.Controls.Add(_lblAllergiesValue, 1, 6);
            _summary.SetColumnSpan(_lblAllergiesValue, 3);

            // ---------------- Tabs ----------------
            _tabs = new TabControl { Dock = DockStyle.Fill, Font = UiStyle.DefaultFont };

            _tabVisits = new TabPage();
            _tabPrescriptions = new TabPage();
            _tabFiles = new TabPage();
            _tabInvoices = new TabPage();

            _tabs.TabPages.Add(_tabVisits);
            _tabs.TabPages.Add(_tabPrescriptions);
            _tabs.TabPages.Add(_tabFiles);
            _tabs.TabPages.Add(_tabInvoices);

            _gridVisits = CreateGrid();
            ConfigureColumn(_colVisitDate, "AppointmentDate", 16);
            ConfigureColumn(_colVisitDoctor, "DoctorName", 20);
            ConfigureColumn(_colVisitType, "VisitType", 12);
            ConfigureColumn(_colVisitExam, "ExamType", 20);
            ConfigureColumn(_colVisitStatus, "Status", 14);
            ConfigureColumn(_colVisitNotes, "Notes", 18);
            _gridVisits.Columns.AddRange(_colVisitDate, _colVisitDoctor, _colVisitType,
                _colVisitExam, _colVisitStatus, _colVisitNotes);
            _gridVisits.CellFormatting += OnVisitsCellFormatting;
            _tabVisits.Controls.Add(_gridVisits);

            _gridPrescriptions = CreateGrid();
            ConfigureColumn(_colRxDate, "CreatedDate", 14);
            ConfigureColumn(_colRxDoctor, "DoctorName", 24);
            ConfigureColumn(_colRxDiagnosis, "Diagnosis", 32);
            ConfigureColumn(_colRxNotes, "Notes", 30);
            _gridPrescriptions.Columns.AddRange(_colRxDate, _colRxDoctor, _colRxDiagnosis, _colRxNotes);
            _gridPrescriptions.CellFormatting += OnPrescriptionsCellFormatting;

            _lblPrescriptionsHidden = CreateHiddenLabel("patients.prescriptionsHidden");
            _tabPrescriptions.Controls.Add(_gridPrescriptions);
            _tabPrescriptions.Controls.Add(_lblPrescriptionsHidden);
            _gridPrescriptions.Visible = _canSeePrescriptions;
            _lblPrescriptionsHidden.Visible = !_canSeePrescriptions;

            _gridFiles = CreateGrid();
            ConfigureColumn(_colFileDate, "UploadDate", 16);
            ConfigureColumn(_colFileName, "FileName", 28);
            ConfigureColumn(_colFileType, "FileType", 12);
            ConfigureColumn(_colFileDescription, "Description", 30);
            ConfigureColumn(_colFileUploadedBy, "UploadedByName", 14);
            _gridFiles.Columns.AddRange(_colFileDate, _colFileName, _colFileType,
                _colFileDescription, _colFileUploadedBy);
            _gridFiles.CellFormatting += OnFilesCellFormatting;

            _lblFilesHidden = CreateHiddenLabel("patients.filesHidden");
            _tabFiles.Controls.Add(_gridFiles);
            _tabFiles.Controls.Add(_lblFilesHidden);
            _gridFiles.Visible = false;
            _lblFilesHidden.Visible = !_canSeeFiles;

            // With the permission the Files tab hosts the real files panel
            // (upload / open / export / delete), not a read-only summary.
            if (_canSeeFiles)
            {
                _filesPanel = new PatientFilesPanel { Dock = DockStyle.Fill };
                _tabFiles.Controls.Add(_filesPanel);
            }

            _gridInvoices = CreateGrid();
            ConfigureColumn(_colInvoiceDate, "InvoiceDate", 14);
            ConfigureColumn(_colInvoiceNumber, "InvoiceID", 9);
            ConfigureColumn(_colInvoiceQueue, "DailyQueueNumber", 8);
            ConfigureColumn(_colInvoiceTotal, "TotalAmount", 11);
            ConfigureColumn(_colInvoicePaid, "AmountPaid", 11);
            ConfigureColumn(_colInvoiceRemaining, "Remaining", 11);
            ConfigureColumn(_colInvoiceStatus, "PaymentStatus", 14);
            ConfigureColumn(_colInvoiceMethod, "PaymentMethod", 12);
            ConfigureColumn(_colInvoiceCreatedBy, "CreatedByName", 10);
            _gridInvoices.Columns.AddRange(_colInvoiceDate, _colInvoiceNumber, _colInvoiceQueue,
                _colInvoiceTotal, _colInvoicePaid, _colInvoiceRemaining,
                _colInvoiceStatus, _colInvoiceMethod, _colInvoiceCreatedBy);
            _gridInvoices.CellFormatting += OnInvoicesCellFormatting;
            _tabInvoices.Controls.Add(_gridInvoices);

            // Align numbers / money / dates.
            UiStyle.CenterGridColumn(_colVisitDate);
            UiStyle.CenterGridColumn(_colVisitType);
            UiStyle.CenterGridColumn(_colVisitStatus);
            UiStyle.CenterGridColumn(_colRxDate);
            UiStyle.CenterGridColumn(_colFileDate);
            UiStyle.CenterGridColumn(_colFileType);
            UiStyle.CenterGridColumn(_colInvoiceDate);
            UiStyle.CenterGridColumn(_colInvoiceNumber);
            UiStyle.CenterGridColumn(_colInvoiceQueue);
            UiStyle.CenterGridColumn(_colInvoiceStatus);
            UiStyle.MoneyGridColumn(_colInvoiceTotal);
            UiStyle.MoneyGridColumn(_colInvoicePaid);
            UiStyle.MoneyGridColumn(_colInvoiceRemaining);

            // ---------------- Footer ----------------
            _lblStatus = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(0, 12, 16, 0),
                Text = string.Empty
            };

            _btnClose = new RoundedButton { Text = L.T("common.close"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnClose);
            _btnClose.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_lblStatus, _btnClose);

            // ---------------- Composition ----------------
            Controls.Add(_tabs);
            Controls.Add(buttons);
            Controls.Add(_summary);
            Controls.Add(header);

            CancelButton = _btnClose;

            ApplyLanguage();
            UpdateSummaryValues();
        }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            await LoadAllAsync();
        }

        /// <summary>Loads the four summaries; a failure is shown in the status label.</summary>
        private async System.Threading.Tasks.Task LoadAllAsync()
        {
            _lblStatus.Text = L.T("common.loading");

            try
            {
                ServiceResult<List<Appointment>> visits = await PatientBLL.GetVisitHistoryAsync(_patient.PatientID);
                if (visits.Success)
                    _gridVisits.DataSource = visits.Data ?? new List<Appointment>();
                else
                    _lblStatus.Text = visits.Message;

                if (_canSeePrescriptions)
                {
                    ServiceResult<List<Prescription>> prescriptions =
                        await PatientBLL.GetPrescriptionHistoryAsync(_patient.PatientID);

                    if (prescriptions.Success)
                        _gridPrescriptions.DataSource = prescriptions.Data ?? new List<Prescription>();
                    else
                        _lblStatus.Text = prescriptions.Message;
                }

                if (_canSeeFiles)
                {
                    // The panel loads the metadata itself (and offers upload / open /
                    // export / delete); the hidden summary grid is no longer used.
                    _filesPanel?.SetPatient(_patient);
                }

                ServiceResult<List<Invoice>> invoices = await PatientBLL.GetInvoicesAsync(_patient.PatientID);
                if (invoices.Success)
                    _gridInvoices.DataSource = invoices.Data ?? new List<Invoice>();
                else
                    _lblStatus.Text = invoices.Message;

                if (string.Equals(_lblStatus.Text, L.T("common.loading"), StringComparison.Ordinal))
                    _lblStatus.Text = string.Empty;
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the patient profile.", ex);
                _lblStatus.Text = L.T("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Grid formatting
        // ------------------------------------------------------------------
        private void OnVisitsCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null) return;

            if (e.ColumnIndex == _colVisitDate.Index && e.Value is DateTime date)
            {
                e.Value = Localization.FormatDateTime(date);
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colVisitType.Index && e.Value is string visitType)
            {
                e.Value = L.T(VisitTypes.ToDisplayKey(visitType));
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colVisitStatus.Index && e.Value is string status)
            {
                e.Value = L.T(AppointmentStatuses.ToDisplayKey(status));
                e.FormattingApplied = true;
            }
        }

        private void OnPrescriptionsCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null) return;

            if (e.ColumnIndex == _colRxDate.Index && e.Value is DateTime date)
            {
                e.Value = Localization.FormatDate(date);
                e.FormattingApplied = true;
            }
        }

        private void OnFilesCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null) return;

            if (e.ColumnIndex == _colFileDate.Index && e.Value is DateTime date)
            {
                e.Value = Localization.FormatDateTime(date);
                e.FormattingApplied = true;
            }
        }

        private void OnInvoicesCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null) return;

            if (e.ColumnIndex == _colInvoiceDate.Index && e.Value is DateTime date)
            {
                e.Value = Localization.FormatDateTime(date);
                e.FormattingApplied = true;
                return;
            }

            if ((e.ColumnIndex == _colInvoiceTotal.Index ||
                 e.ColumnIndex == _colInvoicePaid.Index ||
                 e.ColumnIndex == _colInvoiceRemaining.Index) && e.Value is decimal amount)
            {
                e.Value = Localization.FormatMoney(amount);
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colInvoiceStatus.Index && e.Value is string status)
            {
                e.Value = L.T(InvoiceStatuses.ToDisplayKey(status));
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colInvoiceMethod.Index && e.Value is string method)
            {
                e.Value = L.T(PaymentMethods.ToDisplayKey(method));
                e.FormattingApplied = true;
            }
        }

        // ------------------------------------------------------------------
        //  Summary / localization
        // ------------------------------------------------------------------
        private void UpdateSummaryValues()
        {
            string none = L.T("common.none");

            _lblNameValue.Text = _patient.FullName;
            _lblAgeValue.Text = L.T("patients.ageYears", _patient.Age);
            _lblGenderValue.Text = L.T(_patient.IsMale ? "common.male" : "common.female");
            _lblPhoneValue.Text = string.IsNullOrWhiteSpace(_patient.Phone) ? none : _patient.Phone;
            _lblDobValue.Text = Localization.FormatDate(_patient.DateOfBirth);
            _lblAddressValue.Text = string.IsNullOrWhiteSpace(_patient.Address) ? none : _patient.Address;
            _lblHeightValue.Text = _patient.HeightCm.HasValue
                ? _patient.HeightCm.Value.ToString("0.#", Localization.FormatCulture)
                : none;
            _lblWeightValue.Text = _patient.WeightKg.HasValue
                ? _patient.WeightKg.Value.ToString("0.#", Localization.FormatCulture)
                : none;
            _lblBmiValue.Text = _patient.Bmi.HasValue
                ? _patient.Bmi.Value.ToString("0.0", Localization.FormatCulture)
                : L.T("patients.bmiNone");
            _lblCreatedValue.Text = Localization.FormatDate(_patient.CreatedDate);
            _lblChronicValue.Text = string.IsNullOrWhiteSpace(_patient.ChronicDiseases)
                ? none
                : _patient.ChronicDiseases;

            _lblAllergiesValue.Text = string.IsNullOrWhiteSpace(_patient.Allergies)
                ? none
                : L.T("patients.allergyAlert") + " — " + _patient.Allergies;
            _lblAllergiesValue.ForeColor = _patient.HasAllergies ? UiStyle.Danger : UiStyle.TextPrimary;
            _lblAllergiesValue.Font = _patient.HasAllergies ? UiStyle.BoldFont : UiStyle.DefaultFont;

            string title = L.T("patients.profileTitle", _patient.FullName);
            Text = title;
            _lblTitle.Text = title;
        }

        private void ApplyLanguage()
        {
            _tabVisits.Text = L.T("patients.visits");
            _tabPrescriptions.Text = L.T("prescriptions.history");
            _tabFiles.Text = L.T("patients.files");
            _tabInvoices.Text = L.T("patients.invoices");

            _colVisitDate.HeaderText = L.T("appointments.dateTime");
            _colVisitDoctor.HeaderText = L.T("appointments.doctor");
            _colVisitType.HeaderText = L.T("appointments.visitType");
            _colVisitExam.HeaderText = L.T("appointments.examType");
            _colVisitStatus.HeaderText = L.T("appointments.status");
            _colVisitNotes.HeaderText = L.T("appointments.notes");

            _colRxDate.HeaderText = L.T("prescriptions.date");
            _colRxDoctor.HeaderText = L.T("prescriptions.doctorName");
            _colRxDiagnosis.HeaderText = L.T("prescriptions.diagnosis");
            _colRxNotes.HeaderText = L.T("prescriptions.notes");

            _colFileDate.HeaderText = L.T("files.uploadDate");
            _colFileName.HeaderText = L.T("files.fileName");
            _colFileType.HeaderText = L.T("files.fileType");
            _colFileDescription.HeaderText = L.T("files.description");
            _colFileUploadedBy.HeaderText = L.T("files.uploadedBy");

            _colInvoiceDate.HeaderText = L.T("billing.invoiceDate");
            _colInvoiceNumber.HeaderText = L.T("billing.invoiceNumber");
            _colInvoiceQueue.HeaderText = L.T("billing.queueNumber");
            _colInvoiceTotal.HeaderText = L.T("billing.total");
            _colInvoicePaid.HeaderText = L.T("billing.paidAmount");
            _colInvoiceRemaining.HeaderText = L.T("billing.remaining");
            _colInvoiceStatus.HeaderText = L.T("billing.paymentStatus");
            _colInvoiceMethod.HeaderText = L.T("billing.paymentMethod");
            _colInvoiceCreatedBy.HeaderText = L.T("common.createdBy");

            _lblPrescriptionsHidden.Text = L.T("patients.prescriptionsHidden");
            _lblFilesHidden.Text = L.T("patients.filesHidden");
            _btnClose.Text = L.T("common.close");

            // Summary captions are tagged with their localization key.
            foreach (Control control in _summary.Controls)
            {
                if (control is Label label && label.Tag is string key)
                    label.Text = L.T(key);
            }

            ContentAlignment captionAlignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            ContentAlignment valueAlignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Control control in _summary.Controls)
            {
                if (control is Label label)
                    label.TextAlign = label.Tag is string ? captionAlignment : valueAlignment;
            }

            UpdateSummaryValues();
            Localization.ApplyRtl(this);

            _gridVisits.Refresh();
            _gridPrescriptions.Refresh();
            _gridFiles.Refresh();
            _gridInvoices.Refresh();

            _filesPanel?.ApplyTexts();
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        private static Label CreateCaption(string localizationKey)
        {
            return new Label
            {
                Text = L.T(localizationKey),
                Tag = localizationKey,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0),
                Padding = new Padding(0, 0, 6, 0)
            };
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
                AutoEllipsis = true,
                Margin = new Padding(0),
                Padding = new Padding(0, 0, 6, 0)
            };
        }

        private static Label CreateHiddenLabel(string localizationKey)
        {
            return new Label
            {
                Text = L.T(localizationKey),
                Dock = DockStyle.Fill,
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleCenter,
                BackColor = UiStyle.White,
                Padding = new Padding(24)
            };
        }

        private static DataGridView CreateGrid()
        {
            var grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0),
                BackgroundColor = UiStyle.White
            };
            UiStyle.StyleGrid(grid);
            return grid;
        }

        private static void ConfigureColumn(DataGridViewTextBoxColumn column, string property, int fillWeight)
        {
            column.DataPropertyName = property;
            column.Name = property;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.FillWeight = fillWeight;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.ReadOnly = true;
        }
    }
}
