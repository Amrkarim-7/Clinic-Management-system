using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Step 1 of the new booking wizard.
    ///
    ///  - Two large toggle buttons: "Existing patient" and "New patient".
    ///  - Existing-patient mode: fast search box (name, phone or file number)
    ///    with a results list; selecting a row continues to the appointment step.
    ///    An allergy warning is shown if the selected patient has allergies.
    ///  - New-patient mode: opens PatientForm; on successful save the saved
    ///    patient is returned (the caller then continues to the appointment step).
    ///  - Cancelling returns DialogResult.Cancel and SelectedPatient = null.
    /// </summary>
    public sealed class PatientSearchStepForm : Form
    {
        // ----------------------------------------------------------------
        //  Inner helpers
        // ----------------------------------------------------------------

        /// <summary>Localized entry of the patient results list.</summary>
        private sealed class PatientEntry
        {
            public Patient Patient { get; init; } = new Patient();

            public override string ToString()
            {
                string phone = string.IsNullOrWhiteSpace(Patient.Phone)
                    ? string.Empty
                    : " – " + Patient.Phone;

                string age = Patient.DateOfBirth == default
                    ? string.Empty
                    : " (" + L.T("patients.ageYears", Patient.Age) + ")";

                string fileNo = " #" + Patient.PatientNumber;

                return Patient.FullName + fileNo + phone + age;
            }
        }

        // ----------------------------------------------------------------
        //  Controls
        // ----------------------------------------------------------------

        private readonly Label _lblTitle;
        private readonly Label _lblChooseType;

        // Toggle buttons (Step 1 – choose patient type)
        private readonly RoundedButton _btnExisting;
        private readonly RoundedButton _btnNew;

        // Existing-patient panel
        private readonly Panel _panelExisting;
        private readonly Label _lblSearchHint;
        private readonly TextBox _txtSearch;
        private readonly ListBox _lstResults;
        private readonly Label _lblAllergyWarning;
        private readonly RoundedButton _btnContinue;

        // Bottom cancel button
        private readonly RoundedButton _btnCancel;

        // State
        private Patient? _selectedPatient;
        private bool _busy;
        private bool _modeExisting = true; // default: existing patient

        /// <summary>Debounce timer of the as-you-type search (350 ms, no search button).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        /// <summary>Guards the result list against a stale (slower) response.</summary>
        private int _searchVersion;

        // ----------------------------------------------------------------
        //  Public result
        // ----------------------------------------------------------------

        /// <summary>
        /// The patient the user picked or registered.
        /// Non-null only when DialogResult == OK.
        /// </summary>
        public Patient? SelectedPatient { get; private set; }

        // ----------------------------------------------------------------
        //  Constructor
        // ----------------------------------------------------------------

        public PatientSearchStepForm()
        {
            Text            = L.T("booking.stepPatientTitle");
            Font            = UiStyle.DefaultFont;
            ForeColor       = UiStyle.TextPrimary;
            BackColor       = UiStyle.White;
            StartPosition   = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox     = false;
            MinimizeBox     = false;
            ShowInTaskbar   = false;
            ClientSize      = new Size(620, 540);

            // ---- Header ------------------------------------------------
            var header = new Panel
            {
                Dock      = DockStyle.Top,
                Height    = 58,
                BackColor = UiStyle.CurrentTheme.Primary
            };

            _lblTitle = new Label
            {
                AutoSize  = true,
                ForeColor = UiStyle.CurrentTheme.TextOnPrimary,
                Font      = UiStyle.BoldFont,
                Text      = L.T("booking.stepPatientTitle"),
                Location  = new Point(16, 18)
            };
            header.Controls.Add(_lblTitle);

            // ---- Body --------------------------------------------------
            var body = new TableLayoutPanel
            {
                Dock        = DockStyle.Fill,
                Padding     = new Padding(20, 16, 20, 12),
                ColumnCount = 1,
                RowCount    = 4
            };
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // choose-type label
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // toggle buttons
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // content panel
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // cancel bar

            // "Choose patient type" label
            _lblChooseType = new Label
            {
                AutoSize = true,
                Font     = UiStyle.BoldFont,
                Margin   = new Padding(0, 0, 0, 8)
            };

            // ---- Toggle buttons ----------------------------------------
            _btnExisting = new RoundedButton
            {
                Width  = 240,
                Height = 72,
                Margin = new Padding(0, 0, 12, 12),
                Role   = ButtonVisualRole.Primary
            };
            UiStyle.StylePrimaryButton(_btnExisting);
            _btnExisting.Click += OnExistingClick;

            _btnNew = new RoundedButton
            {
                Width  = 240,
                Height = 72,
                Margin = new Padding(0, 0, 0, 12),
                Role   = ButtonVisualRole.Secondary
            };
            UiStyle.StyleSecondaryButton(_btnNew);
            _btnNew.Click += OnNewClick;

            var toggleRow = new FlowLayoutPanel
            {
                AutoSize    = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents  = false,
                Margin = new Padding(0)
            };
            toggleRow.Controls.Add(_btnExisting);
            toggleRow.Controls.Add(_btnNew);

            // ---- Existing-patient panel ---------------------------------
            _panelExisting = new Panel { Dock = DockStyle.Fill };

            _lblSearchHint = new Label
            {
                AutoSize = true,
                Margin   = new Padding(0, 0, 0, 4)
            };
            UiStyle.StyleHintLabel(_lblSearchHint);

            _txtSearch = new TextBox { Width = 400, Margin = new Padding(0, 0, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            var searchRow = new FlowLayoutPanel
            {
                AutoSize      = true,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents  = false,
                Margin        = new Padding(0, 0, 0, 6)
            };
            searchRow.Controls.Add(_txtSearch);

            _lstResults = new ListBox
            {
                Height            = 180,
                Dock              = DockStyle.None,
                Width             = 560,
                IntegralHeight    = false,
                ScrollAlwaysVisible = true,
                Margin            = new Padding(0, 0, 0, 6)
            };
            _lstResults.SelectedIndexChanged += OnPatientSelected;

            _lblAllergyWarning = new Label
            {
                AutoSize  = false,
                Width     = 560,
                Height    = 32,
                ForeColor = UiStyle.CurrentTheme.Danger,
                Font      = UiStyle.BoldFont,
                Text      = string.Empty,
                Visible   = false,
                Margin    = new Padding(0, 0, 0, 6)
            };

            _btnContinue = new RoundedButton { Width = 160, Height = 36 };
            UiStyle.StylePrimaryButton(_btnContinue);
            _btnContinue.Enabled = false;
            _btnContinue.Click += OnContinueClick;

            var existingLayout = new TableLayoutPanel
            {
                Dock        = DockStyle.Fill,
                ColumnCount = 1,
                RowCount    = 5,
                AutoSize    = false
            };
            existingLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // hint
            existingLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // search row
            existingLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100)); // list
            existingLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // allergy
            existingLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));  // continue
            existingLayout.Controls.Add(_lblSearchHint, 0, 0);
            existingLayout.Controls.Add(searchRow, 0, 1);
            existingLayout.Controls.Add(_lstResults, 0, 2);
            existingLayout.Controls.Add(_lblAllergyWarning, 0, 3);
            existingLayout.Controls.Add(_btnContinue, 0, 4);
            _panelExisting.Controls.Add(existingLayout);

            // ---- Cancel button (always visible) -------------------------
            _btnCancel = new RoundedButton { Width = 100, Height = 32 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.Click += (_, __) => { DialogResult = DialogResult.Cancel; Close(); };

            var bottomBar = new FlowLayoutPanel
            {
                AutoSize      = true,
                Dock          = DockStyle.Bottom,
                FlowDirection = FlowDirection.RightToLeft,
                Padding       = new Padding(0, 8, 0, 0)
            };
            bottomBar.Controls.Add(_btnCancel);

            // ---- Assemble body -----------------------------------------
            body.Controls.Add(_lblChooseType, 0, 0);
            body.Controls.Add(toggleRow, 0, 1);
            body.Controls.Add(_panelExisting, 0, 2);
            body.Controls.Add(bottomBar, 0, 3);

            Controls.Add(body);
            Controls.Add(header);

            // Apply texts and start in "existing" mode
            ApplyLanguage();
            SetMode(existingMode: true);

            // Debounced live search: the results list updates while typing.
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        // ----------------------------------------------------------------
        //  Language
        // ----------------------------------------------------------------

        private void ApplyLanguage()
        {
            Text = L.T("booking.stepPatientTitle");
            _lblTitle.Text    = L.T("booking.stepPatientTitle");
            _lblChooseType.Text = L.T("booking.choosePatientType");
            _btnExisting.Text = L.T("booking.existingPatient");
            _btnNew.Text      = L.T("booking.newPatient");
            _lblSearchHint.Text  = L.T("booking.searchHint");
            _txtSearch.PlaceholderText = L.T("booking.searchPlaceholder");
            _btnContinue.Text = L.T("booking.continue");
            _btnCancel.Text   = L.T("common.cancel");
            Localization.ApplyRtl(this);
        }

        // ----------------------------------------------------------------
        //  Mode switching (Existing / New)
        // ----------------------------------------------------------------

        private void SetMode(bool existingMode)
        {
            _modeExisting = existingMode;

            // Toggle button styles: selected one is Primary, other Secondary
            if (existingMode)
            {
                UiStyle.StylePrimaryButton(_btnExisting);
                UiStyle.StyleSecondaryButton(_btnNew);
            }
            else
            {
                UiStyle.StyleSecondaryButton(_btnExisting);
                UiStyle.StylePrimaryButton(_btnNew);
            }

            _panelExisting.Visible = existingMode;
        }

        private void OnExistingClick(object? sender, EventArgs e)
        {
            if (!_modeExisting)
            {
                SetMode(existingMode: true);
                _txtSearch.Focus();
            }
        }

        private async void OnNewClick(object? sender, EventArgs e)
        {
            SetMode(existingMode: false);
            await OpenPatientFormAsync();
        }

        // ----------------------------------------------------------------
        //  New-patient flow
        // ----------------------------------------------------------------

        private async Task OpenPatientFormAsync()
        {
            if (_busy) return;

            // Doctor/Receptionist: both can register patients (PatientsCreate)
            if (!PermissionService.CurrentUserCan(Permission.PatientsCreate))
            {
                MessageBox.Show(
                    L.T("msg.noPermission"),
                    L.T("booking.stepPatientTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
                SetMode(existingMode: true);
                return;
            }

            using var form = new PatientForm(null);

            if (form.ShowDialog(this) != DialogResult.OK)
            {
                // Cancelled: return to step 1 (existing-patient mode)
                SetMode(existingMode: true);
                return;
            }

            // Registration succeeded — load the full record from the DB so we
            // have all columns (including allergies, DOB, etc.).
            Patient saved = form.SavedPatient;
            SetBusy(true);
            try
            {
                ServiceResult<Patient> full = await PatientBLL.GetByIdAsync(saved.PatientID);
                if (full.Success && full.Data != null)
                    saved = full.Data;
            }
            catch (Exception ex)
            {
                Logger.Error("Could not reload newly registered patient.", ex);
            }
            finally
            {
                SetBusy(false);
            }

            // Automatically continue to the appointment step.
            AcceptWithPatient(saved);
        }

        // ----------------------------------------------------------------
        //  Existing-patient search
        // ----------------------------------------------------------------

        private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode == Keys.Enter)
            {
                e.SuppressKeyPress = true;
                _searchTimer.Stop();
                await DoSearchAsync();
            }
        }

        /// <summary>Restarts the 350 ms debounce on every keystroke (no search button).</summary>
        private void OnSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await DoSearchAsync();
        }

        private async Task DoSearchAsync()
        {
            if (_busy) return;

            // A newer keystroke invalidates the query that is still running.
            int version = ++_searchVersion;

            SetBusy(true);
            _lstResults.Items.Clear();
            _selectedPatient = null;
            _lblAllergyWarning.Visible = false;
            _btnContinue.Enabled = false;

            try
            {
                // Use AppointmentBLL.SearchPatientsAsync — parameterized LIKE,
                // first 20 matches, only non-deleted patients of the session clinic.
                ServiceResult<List<Patient>> result =
                    await AppointmentBLL.SearchPatientsAsync(_txtSearch.Text);

                // The search text changed while this query ran: drop the result.
                if (version != _searchVersion) return;

                if (!result.Success)
                {
                    MessageBox.Show(
                        result.Message,
                        L.T("booking.stepPatientTitle"),
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning,
                        MessageBoxDefaultButton.Button1,
                        L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
                    return;
                }

                _lstResults.BeginUpdate();
                try
                {
                    _lstResults.Items.Clear();
                    foreach (Patient p in result.Data ?? new List<Patient>())
                        _lstResults.Items.Add(new PatientEntry { Patient = p });
                }
                finally
                {
                    _lstResults.EndUpdate();
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Patient search failed in booking wizard.", ex);
                MessageBox.Show(
                    L.T("msg.error"),
                    L.T("booking.stepPatientTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error,
                    MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void OnPatientSelected(object? sender, EventArgs e)
        {
            if (_lstResults.SelectedItem is not PatientEntry entry)
            {
                _selectedPatient = null;
                _lblAllergyWarning.Visible = false;
                _btnContinue.Enabled = false;
                return;
            }

            _selectedPatient = entry.Patient;
            _btnContinue.Enabled = true;

            // Show allergy warning if the patient has any recorded allergies.
            if (!string.IsNullOrWhiteSpace(_selectedPatient.Allergies))
            {
                _lblAllergyWarning.Text = L.T("prescriptions.allergyBanner", _selectedPatient.Allergies);
                _lblAllergyWarning.Visible = true;
            }
            else
            {
                _lblAllergyWarning.Visible = false;
            }
        }

        private void OnContinueClick(object? sender, EventArgs e)
        {
            if (_selectedPatient == null)
            {
                MessageBox.Show(
                    L.T("booking.selectPatientFirst"),
                    L.T("booking.stepPatientTitle"),
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
                return;
            }

            AcceptWithPatient(_selectedPatient);
        }

        // ----------------------------------------------------------------
        //  Helpers
        // ----------------------------------------------------------------

        private void AcceptWithPatient(Patient patient)
        {
            SelectedPatient = patient;
            DialogResult    = DialogResult.OK;
            Close();
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _txtSearch.Enabled = !busy;
            _lstResults.Enabled = !busy;
            _btnExisting.Enabled = !busy;
            _btnNew.Enabled = !busy;
            _btnContinue.Enabled = !busy && _selectedPatient != null;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // ----------------------------------------------------------------
        //  Lifecycle
        // ----------------------------------------------------------------

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            ApplyLanguage();
            _txtSearch.Focus();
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
