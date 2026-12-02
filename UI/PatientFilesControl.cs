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
    /// Patient files module (Doctor / SuperAdmin).
    ///
    /// Pick a patient with a name / phone search, then upload, view, export or
    /// delete the files of that patient. The work is done by
    /// <see cref="PatientFilesPanel"/>, which is also embedded in the Files tab
    /// of the patient profile, so both screens behave exactly the same.
    /// </summary>
    public sealed class PatientFilesControl : BaseUserControl
    {
        /// <summary>Entry of the patient search combo box.</summary>
        private sealed class PatientChoice
        {
            public Patient Patient { get; init; } = new Patient();

            public override string ToString()
            {
                string phone = string.IsNullOrWhiteSpace(Patient.Phone) ? string.Empty : " - " + Patient.Phone;
                return Patient.FullName + phone;
            }
        }

        private readonly Label _lblTitle;
        private readonly Label _lblHint;
        private readonly Label _lblNoClinic;

        private readonly TextBox _txtPatientSearch;
        private readonly ComboBox _cboPatient;
        private readonly Button _btnClearPatient;

        private readonly PatientFilesPanel _panel;

        private bool _loadingPatients;

        /// <summary>Debounce timer of the live patient search (350 ms, no search button).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        /// <summary>Guards the combo box against a stale (slower) response.</summary>
        private int _searchVersion;

        public PatientFilesControl()
        {
            _lblTitle = new Label
            {
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                AutoSize = true,
                Margin = new Padding(0, 0, 0, 4)
            };

            _lblHint = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(0, 0, 0, 6)
            };

            _lblNoClinic = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 34,
                Visible = false,
                Margin = new Padding(0, 0, 0, 8)
            };
            UiStyle.StyleDangerLabel(_lblNoClinic);
            _lblNoClinic.AutoSize = false;
            _lblNoClinic.Dock = DockStyle.Top;

            // ---------------- Patient selection ----------------
            // Live search: the result list updates while typing (350 ms debounce),
            // there is no search button any more.
            _txtPatientSearch = new TextBox { Width = 300, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtPatientSearch);
            _txtPatientSearch.TextChanged += OnSearchTextChanged;
            _txtPatientSearch.KeyDown += OnSearchKeyDown;

            _cboPatient = new ComboBox { Width = 340, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleTextBox(_cboPatient);
            _cboPatient.SelectedIndexChanged += OnPatientSelected;

            _btnClearPatient = new RoundedButton { Text = L.T("common.clear"), Width = 100, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnClearPatient);
            _btnClearPatient.Click += OnClearPatientClick;

            var patientRow = UiStyle.CreateToolbar();
            patientRow.Margin = new Padding(0, 0, 0, 8);
            patientRow.Controls.Add(_txtPatientSearch);
            patientRow.Controls.Add(_cboPatient);
            patientRow.Controls.Add(_btnClearPatient);

            _panel = new PatientFilesPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblHint, 0, 1);
            root.Controls.Add(_lblNoClinic, 0, 2);
            root.Controls.Add(patientRow, 0, 3);
            root.Controls.Add(_panel, 0, 4);

            Controls.Add(root);

            // Debounced live patient search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "files.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.PatientFilesView))
            {
                DenyAccess();
                return;
            }

            if (!HasClinic)
            {
                _lblNoClinic.Visible = true;
                _panel.SetPatient(null);
                UpdateButtons();
                return;
            }

            await RunSafeAsync(LoadPatientsAsync);
        }

        // ------------------------------------------------------------------
        //  Patients
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadPatientsAsync()
        {
            if (!HasClinic) return;

            int version = ++_searchVersion;

            _loadingPatients = true;
            try
            {
                ServiceResult<List<Patient>> result =
                    await PrescriptionBLL.SearchPatientsAsync(_txtPatientSearch.Text);

                // A newer keystroke invalidated this query.
                if (version != _searchVersion) return;

                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                int selectedId = SelectedPatientId();

                _cboPatient.BeginUpdate();
                try
                {
                    _cboPatient.Items.Clear();

                    foreach (Patient patient in result.Data ?? new List<Patient>())
                        _cboPatient.Items.Add(new PatientChoice { Patient = patient });
                }
                finally
                {
                    _cboPatient.EndUpdate();
                }

                if (selectedId > 0)
                {
                    for (int index = 0; index < _cboPatient.Items.Count; index++)
                    {
                        if (_cboPatient.Items[index] is PatientChoice choice &&
                            choice.Patient.PatientID == selectedId)
                        {
                            _cboPatient.SelectedIndex = index;
                            break;
                        }
                    }
                }

                UpdateButtons();
            }
            finally
            {
                _loadingPatients = false;
            }
        }

        private int SelectedPatientId()
        {
            return _cboPatient.SelectedItem is PatientChoice choice ? choice.Patient.PatientID : 0;
        }

        private async void OnPatientSelected(object? sender, EventArgs e)
        {
            if (_loadingPatients) return;
            if (_cboPatient.SelectedItem is not PatientChoice choice) return;

            ServiceResult<Patient> result = await PatientBLL.GetByIdAsync(choice.Patient.PatientID);

            if (!result.Success || result.Data == null)
            {
                ShowWarning(result.Message);
                return;
            }

            _panel.SetPatient(result.Data);
            UpdateButtons();
        }

        private void OnClearPatientClick(object? sender, EventArgs e)
        {
            _loadingPatients = true;
            try
            {
                _cboPatient.SelectedIndex = -1;
            }
            finally
            {
                _loadingPatients = false;
            }

            _panel.SetPatient(null);
            UpdateButtons();
        }

        private void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            _ = RunSafeAsync(LoadPatientsAsync);
        }

        /// <summary>Restarts the 350 ms debounce on every keystroke.</summary>
        private void OnSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await RunSafeAsync(LoadPatientsAsync);
        }

        // ------------------------------------------------------------------
        //  Localization / state
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool hasClinic = HasClinic;

            _txtPatientSearch.Enabled = hasClinic;
            _cboPatient.Enabled = hasClinic;
            _btnClearPatient.Enabled = hasClinic && SelectedPatientId() > 0;
        }

        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("files.title");
            _lblHint.Text = L.T("files.patientHint");
            _lblNoClinic.Text = L.T("files.noClinic");

            _txtPatientSearch.PlaceholderText = L.T("files.searchPlaceholder");
            _btnClearPatient.Text = L.T("common.clear");

            _lblNoClinic.TextAlign = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _panel.ApplyTexts();
            _lblNoClinic.Visible = !HasClinic;
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _searchTimer.Stop();
                _searchTimer.Dispose();
            }

            base.Dispose(disposing);
        }
    }
}
