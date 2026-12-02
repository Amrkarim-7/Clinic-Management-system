using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Prescriptions module (Doctor / SuperAdmin only, enforced by the permission
    /// matrix and again by <see cref="PrescriptionBLL"/>).
    ///
    ///  - the patient is picked with ONE live search box (name / phone / file
    ///    number, no search button) and a result list right under it; the allergies
    ///    and the chronic diseases of the patient are displayed prominently at the top,
    ///  - diagnosis, notes and a grid of medicine lines (dose, frequency,
    ///    duration, instructions); every medicine goes through the autocomplete
    ///    dictionary and the ALLERGY ALERT of <see cref="PrescriptionItemForm"/>,
    ///  - the history of the selected patient is shown next to the editor and can
    ///    be opened read-only (reprint arrives with the printer),
    ///  - all rules (clinic scoping, validation, audit log, allergy audit) live in
    ///    <see cref="PrescriptionBLL"/>; this screen never touches SQL.
    /// </summary>
    public sealed class PrescriptionsControl : BaseUserControl
    {
        /// <summary>Entry of the live patient search result list.</summary>
        private sealed class PatientChoice
        {
            public Patient Patient { get; init; } = new Patient();

            public override string ToString()
            {
                string phone = string.IsNullOrWhiteSpace(Patient.Phone)
                    ? string.Empty
                    : " - " + Patient.Phone;

                // The file number (PatientID) is shown too, because the live search
                // also matches it.
                return Patient.FullName + phone + "  (#" + Patient.PatientID + ")";
            }
        }

        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;

        private readonly TextBox _txtPatientSearch;
        private readonly ListBox _lstPatientResults;
        private readonly Button _btnClearPatient;

        private readonly Label _lblSelectedPatient;
        private readonly Label _lblAllergy;
        private readonly Label _lblChronic;

        private readonly Label _lblDiagnosisCaption;
        private readonly TextBox _txtDiagnosis;
        private readonly Label _lblNotesCaption;
        private readonly TextBox _txtNotes;

        private readonly Button _btnAddItem;
        private readonly Button _btnEditItem;
        private readonly Button _btnRemoveItem;
        private readonly Label _lblItemsCount;

        private readonly DataGridView _gridItems;
        private readonly Label _lblEditorHint;

        private readonly Button _btnSave;
        private readonly Button _btnPrintA5;
        private readonly Button _btnPrintA4;

        private readonly Label _lblHistoryTitle;
        private readonly Label _lblHistoryHint;
        private readonly DataGridView _gridHistory;
        private readonly Button _btnViewHistory;
        private readonly Button _btnReprint;

        private readonly DataGridViewTextBoxColumn _colItemMedicine = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colItemDose = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colItemFrequency = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colItemDuration = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colItemInstructions = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _colHistoryId = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colHistoryDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colHistoryDoctor = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colHistoryDiagnosis = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colHistoryItems = new DataGridViewTextBoxColumn();

        private readonly BindingList<PrescriptionItem> _items = new BindingList<PrescriptionItem>();
        private readonly ToolTip _toolTip = new ToolTip();

        private Patient? _patient;
        private bool _loadingPatients;
        private bool _loadingHistory;

        /// <summary>Debounce timer of the live patient search (350 ms, no search button).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        /// <summary>Guards the result list against a stale (slower) response.</summary>
        private int _searchVersion;

        public PrescriptionsControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            _lblNoClinic = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 34,
                Visible = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 0, 8)
            };
            UiStyle.StyleDangerLabel(_lblNoClinic);
            _lblNoClinic.AutoSize = false;
            _lblNoClinic.Dock = DockStyle.Top;

            // ---------------- Patient selection ----------------
            // ONE search box like the Patients screen: typing searches the patients
            // (name / phone / file number) and the results list appears right under
            // the box and updates while typing. There is no search button.
            _txtPatientSearch = new TextBox { Width = 340, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtPatientSearch);
            _txtPatientSearch.TextChanged += OnPatientSearchTextChanged;
            _txtPatientSearch.KeyDown += OnPatientSearchKeyDown;

            _btnClearPatient = new RoundedButton { Text = L.T("common.clear"), Width = 100, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnClearPatient);
            _btnClearPatient.Click += OnClearPatientClick;

            var patientRow = UiStyle.CreateToolbar();
            patientRow.Margin = new Padding(0, 0, 0, 2);
            patientRow.Controls.Add(_txtPatientSearch);
            patientRow.Controls.Add(_btnClearPatient);

            // Results of the live search, shown directly below the search box.
            _lstPatientResults = new ListBox
            {
                Dock = DockStyle.Top,
                Height = 170,
                IntegralHeight = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiStyle.DefaultFont,
                BackColor = UiStyle.White,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 0, 0, 4),
                Visible = false
            };
            _lstPatientResults.SelectedIndexChanged += OnPatientResultSelected;

            // ---------------- Patient banner ----------------
            _lblSelectedPatient = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 32,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                BackColor = UiStyle.MaroonSoft,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                Margin = new Padding(0, 0, 0, 4)
            };

            _lblAllergy = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 32,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextMuted,
                BackColor = UiStyle.Background,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                AutoEllipsis = true,
                Margin = new Padding(0, 0, 0, 2)
            };

            _lblChronic = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 26,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(10, 0, 10, 0),
                AutoEllipsis = true,
                Margin = new Padding(0, 0, 0, 6)
            };

            _toolTip.SetToolTip(_lblAllergy, string.Empty);

            var banner = new Panel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = UiStyle.Background,
                Margin = new Padding(0)
            };
            banner.Controls.Add(_lblChronic);
            banner.Controls.Add(_lblAllergy);
            banner.Controls.Add(_lblSelectedPatient);

            // ---------------- Editor ----------------
            _lblDiagnosisCaption = CreateCaption("prescriptions.diagnosis");
            _txtDiagnosis = new TextBox
            {
                Multiline = true,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                Margin = new Padding(0, 0, 0, 6)
            };
            UiStyle.StyleTextBox(_txtDiagnosis);

            _lblNotesCaption = CreateCaption("prescriptions.notes");
            _txtNotes = new TextBox
            {
                Multiline = true,
                Dock = DockStyle.Fill,
                ScrollBars = ScrollBars.Vertical,
                Margin = new Padding(0, 0, 0, 6)
            };
            UiStyle.StyleTextBox(_txtNotes);

            _btnAddItem = new RoundedButton { Text = L.T("prescriptions.addItem"), Width = 140 };
            UiStyle.StylePrimaryButton(_btnAddItem);
            _btnAddItem.Click += OnAddItemClick;

            _btnEditItem = new RoundedButton { Text = L.T("common.edit"), Width = 100 };
            UiStyle.StyleSecondaryButton(_btnEditItem);
            _btnEditItem.Click += OnEditItemClick;

            _btnRemoveItem = new RoundedButton { Text = L.T("prescriptions.removeItem"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnRemoveItem);
            _btnRemoveItem.Click += OnRemoveItemClick;

            _lblItemsCount = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(12, 12, 0, 0)
            };

            var itemsRow = UiStyle.CreateToolbar();
            itemsRow.Margin = new Padding(0, 0, 0, 4);
            itemsRow.Controls.Add(_btnAddItem);
            itemsRow.Controls.Add(_btnEditItem);
            itemsRow.Controls.Add(_btnRemoveItem);
            itemsRow.Controls.Add(_lblItemsCount);

            _gridItems = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_gridItems);
            _gridItems.DataSource = _items;

            ConfigureColumn(_colItemMedicine, "MedicineName", 34);
            ConfigureColumn(_colItemDose, "Dose", 14);
            ConfigureColumn(_colItemFrequency, "Frequency", 18);
            ConfigureColumn(_colItemDuration, "Duration", 12);
            ConfigureColumn(_colItemInstructions, "Instructions", 22);
            _gridItems.Columns.AddRange(_colItemMedicine, _colItemDose, _colItemFrequency,
                _colItemDuration, _colItemInstructions);
            _gridItems.CellDoubleClick += (_, e) =>
            {
                if (e.RowIndex >= 0) OnEditItemClick(this, EventArgs.Empty);
            };
            _gridItems.SelectionChanged += (_, _) => UpdateButtons();

            _lblEditorHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Margin = new Padding(0, 4, 0, 4)
            };

            _btnSave = new RoundedButton { Text = L.T("prescriptions.save"), Width = 180 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnPrintA5 = new RoundedButton { Text = L.T("prescriptions.printA5"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnPrintA5);
            _btnPrintA5.Click += async (_, _) => await SaveAndPrintAsync(false);

            _btnPrintA4 = new RoundedButton { Text = L.T("prescriptions.printA4"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnPrintA4);
            _btnPrintA4.Click += async (_, _) => await SaveAndPrintAsync(true);

            var saveRow = UiStyle.CreateToolbar();
            saveRow.Margin = new Padding(0, 4, 0, 0);
            saveRow.Controls.Add(_btnSave);
            saveRow.Controls.Add(_btnPrintA5);
            saveRow.Controls.Add(_btnPrintA4);

            var editor = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 8,
                BackColor = UiStyle.Background
            };
            editor.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));   // diagnosis caption
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));   // diagnosis
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));   // notes caption
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 56F));   // notes
            editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // items toolbar
            editor.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // items grid
            editor.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));   // hint
            editor.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // save

            editor.Controls.Add(_lblDiagnosisCaption, 0, 0);
            editor.Controls.Add(_txtDiagnosis, 0, 1);
            editor.Controls.Add(_lblNotesCaption, 0, 2);
            editor.Controls.Add(_txtNotes, 0, 3);
            editor.Controls.Add(itemsRow, 0, 4);
            editor.Controls.Add(_gridItems, 0, 5);
            editor.Controls.Add(_lblEditorHint, 0, 6);
            editor.Controls.Add(saveRow, 0, 7);

            // ---------------- History ----------------
            _lblHistoryTitle = CreateCaption("prescriptions.historyTitle");
            _lblHistoryTitle.Font = UiStyle.HeaderFont;
            _lblHistoryTitle.ForeColor = UiStyle.Maroon;
            _lblHistoryTitle.Height = 30;

            _lblHistoryHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Height = 24,
                Padding = new Padding(0, 0, 0, 4)
            };

            _gridHistory = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_gridHistory);

            ConfigureColumn(_colHistoryId, "PrescriptionID", 8);
            ConfigureColumn(_colHistoryDate, "CreatedDate", 15);
            ConfigureColumn(_colHistoryDoctor, "DoctorName", 22);
            ConfigureColumn(_colHistoryDiagnosis, "Diagnosis", 35);
            ConfigureColumn(_colHistoryItems, "ItemCount", 8);
            UiStyle.CenterGridColumn(_colHistoryId);
            UiStyle.CenterGridColumn(_colHistoryDate);
            UiStyle.CenterGridColumn(_colHistoryItems);
            _gridHistory.Columns.AddRange(_colHistoryId, _colHistoryDate, _colHistoryDoctor,
                _colHistoryDiagnosis, _colHistoryItems);
            _gridHistory.CellFormatting += OnHistoryCellFormatting;
            _gridHistory.CellDoubleClick += (_, e) =>
            {
                if (e.RowIndex >= 0) OnViewHistoryClick(this, EventArgs.Empty);
            };
            _gridHistory.SelectionChanged += (_, _) => UpdateButtons();

            _btnViewHistory = new RoundedButton { Text = L.T("prescriptions.view"), Width = 140 };
            UiStyle.StyleSecondaryButton(_btnViewHistory);
            _btnViewHistory.Click += OnViewHistoryClick;

            _btnReprint = new RoundedButton { Text = L.T("prescriptions.reprint"), Width = 150 };
            UiStyle.StyleSecondaryButton(_btnReprint);
            _btnReprint.Click += OnReprintClick;

            var historyButtons = UiStyle.CreateToolbar();
            historyButtons.Margin = new Padding(0, 4, 0, 0);
            historyButtons.Controls.Add(_btnViewHistory);
            historyButtons.Controls.Add(_btnReprint);

            var historyPanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiStyle.Background
            };
            historyPanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            historyPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));
            historyPanel.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));
            historyPanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            historyPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            historyPanel.Controls.Add(_lblHistoryTitle, 0, 0);
            historyPanel.Controls.Add(_lblHistoryHint, 0, 1);
            historyPanel.Controls.Add(_gridHistory, 0, 2);
            historyPanel.Controls.Add(historyButtons, 0, 3);

            // ---------------- Split (editor | history) ----------------
            var split = new SplitContainer
            {
                Dock = DockStyle.Fill,
                Orientation = Orientation.Vertical,
                SplitterWidth = 8,
                BackColor = UiStyle.Background
            };
            split.Panel1.Controls.Add(editor);
            split.Panel2.Controls.Add(historyPanel);
            split.Resize += (_, _) =>
            {
                // Keep 60 % / 40 % on resize, without exceptions on a tiny window.
                try
                {
                    int distance = (int)(split.Width * 0.6);
                    if (distance > split.Panel1MinSize &&
                        distance < split.Width - split.Panel2MinSize - split.SplitterWidth)
                    {
                        split.SplitterDistance = distance;
                    }
                }
                catch (InvalidOperationException) { /* the split is too small */ }
            };

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // no clinic
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // patient search box
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // patient results list
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // banner
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            _lblEditorHint.Tag = "hint";

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(patientRow, 0, 2);
            root.Controls.Add(_lstPatientResults, 0, 3);
            root.Controls.Add(banner, 0, 4);
            root.Controls.Add(split, 0, 5);

            Controls.Add(root);

            // Debounced live patient search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnPatientSearchTimerTick;

            UpdateButtons();
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "prescriptions.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.PrescriptionsView))
            {
                DenyAccess();
                return;
            }

            if (!HasClinic)
            {
                _lblNoClinic.Visible = true;
                UpdateButtons();
                return;
            }

            await RunSafeAsync(LoadPatientsAsync);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _searchTimer.Stop();
                _searchTimer.Dispose();
                _toolTip.Dispose();
            }

            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------
        //  Patients
        // ------------------------------------------------------------------
        /// <summary>
        /// Live search (name / phone / file number): fills the result list that is
        /// shown directly under the search box. A stale response (a newer keystroke
        /// is already running) is dropped.
        /// </summary>
        private async System.Threading.Tasks.Task LoadPatientsAsync()
        {
            if (!HasClinic) return;

            int version = ++_searchVersion;

            ServiceResult<List<Patient>> result =
                await PrescriptionBLL.SearchPatientsAsync(_txtPatientSearch.Text);

            if (version != _searchVersion) return;

            if (!result.Success)
            {
                ShowWarning(result.Message);
                return;
            }

            _loadingPatients = true;
            try
            {
                _lstPatientResults.BeginUpdate();
                try
                {
                    _lstPatientResults.Items.Clear();

                    foreach (Patient patient in result.Data ?? new List<Patient>())
                        _lstPatientResults.Items.Add(new PatientChoice { Patient = patient });
                }
                finally
                {
                    _lstPatientResults.EndUpdate();
                }
            }
            finally
            {
                _loadingPatients = false;
            }

            _lstPatientResults.Visible = _lstPatientResults.Items.Count > 0;
        }

        /// <summary>Restarts the 350 ms debounce on every keystroke.</summary>
        private void OnPatientSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnPatientSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await RunSafeAsync(LoadPatientsAsync);
        }

        private async void OnPatientResultSelected(object? sender, EventArgs e)
        {
            if (_loadingPatients) return;
            if (_lstPatientResults.SelectedItem is not PatientChoice choice) return;

            // The list folds away once the patient is chosen; it comes back with
            // the next search.
            _lstPatientResults.Visible = false;

            await LoadPatientAsync(choice.Patient.PatientID);
        }

        private void OnClearPatientClick(object? sender, EventArgs e)
        {
            ClearPatientSelection(clearSearch: true);
            _txtPatientSearch.Focus();
        }

        /// <summary>
        /// Clears the search box, the result list, the selected patient and the
        /// editor. Used by the Clear button and after a prescription is finished.
        /// </summary>
        private void ClearPatientSelection(bool clearSearch)
        {
            _loadingPatients = true;
            try
            {
                _lstPatientResults.ClearSelected();
                _lstPatientResults.SelectedIndex = -1;
                _lstPatientResults.Items.Clear();
                _lstPatientResults.Visible = false;

                if (clearSearch)
                {
                    _txtPatientSearch.Text = string.Empty;
                    _searchTimer.Stop(); // clearing the text must not start a search
                }
            }
            finally
            {
                _loadingPatients = false;
            }

            _patient = null;
            _items.Clear();
            _txtDiagnosis.Text = string.Empty;
            _txtNotes.Text = string.Empty;
            _gridHistory.DataSource = new List<Prescription>();

            UpdatePatientBanner();
            UpdateItemsCount();
            UpdateButtons();
        }

        /// <summary>Loads the full patient (fresh allergies) and the prescription history.</summary>
        private async System.Threading.Tasks.Task LoadPatientAsync(int patientId)
        {
            ServiceResult<Patient> result = await PatientBLL.GetByIdAsync(patientId);

            if (!result.Success || result.Data == null)
            {
                ShowWarning(result.Message);
                return;
            }

            _patient = result.Data;

            // A different patient must never inherit the medicines of the previous one.
            _items.Clear();
            _txtDiagnosis.Text = string.Empty;
            _txtNotes.Text = string.Empty;

            UpdatePatientBanner();
            UpdateItemsCount();
            UpdateButtons();

            await LoadHistoryAsync();
        }

        private void UpdatePatientBanner()
        {
            if (_patient == null)
            {
                _lblSelectedPatient.Text = L.T("prescriptions.noPatientSelected");
                _lblSelectedPatient.ForeColor = UiStyle.TextMuted;
                _lblSelectedPatient.BackColor = UiStyle.Background;

                _lblAllergy.Text = L.T("prescriptions.selectPatientFirst");
                _lblAllergy.ForeColor = UiStyle.TextMuted;
                _lblAllergy.BackColor = UiStyle.Background;

                _lblChronic.Text = string.Empty;
                _toolTip.SetToolTip(_lblAllergy, string.Empty);
                return;
            }

            string phone = string.IsNullOrWhiteSpace(_patient.Phone) ? string.Empty : " - " + _patient.Phone;
            _lblSelectedPatient.Text = L.T("prescriptions.selectedPatient", _patient.FullName + phone) +
                                       "   |   " + L.T("patients.ageYears", _patient.Age);
            _lblSelectedPatient.ForeColor = UiStyle.Maroon;
            _lblSelectedPatient.BackColor = UiStyle.MaroonSoft;

            if (_patient.HasAllergies)
            {
                _lblAllergy.Text = L.T("prescriptions.allergyBanner", _patient.Allergies);
                _lblAllergy.ForeColor = UiStyle.Danger;
                _lblAllergy.BackColor = UiStyle.DangerLight;
            }
            else
            {
                _lblAllergy.Text = L.T("prescriptions.noAllergies");
                _lblAllergy.ForeColor = UiStyle.TextMuted;
                _lblAllergy.BackColor = UiStyle.Background;
            }

            _lblChronic.Text = _patient.HasChronicDiseases
                ? L.T("prescriptions.chronicBanner", _patient.ChronicDiseases)
                : string.Empty;

            _toolTip.SetToolTip(_lblAllergy, _lblAllergy.Text);
            _toolTip.SetToolTip(_lblChronic, _lblChronic.Text);
        }

        // ------------------------------------------------------------------
        //  History
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadHistoryAsync()
        {
            if (_patient == null)
            {
                _gridHistory.DataSource = new List<Prescription>();
                return;
            }

            if (_loadingHistory) return;

            _loadingHistory = true;
            try
            {
                ServiceResult<List<Prescription>> result =
                    await PrescriptionBLL.GetHistoryAsync(_patient.PatientID);

                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                _gridHistory.DataSource = result.Data ?? new List<Prescription>();
                UpdateButtons();
            }
            finally
            {
                _loadingHistory = false;
            }
        }

        private async void OnViewHistoryClick(object? sender, EventArgs e)
        {
            if (_gridHistory.CurrentRow?.DataBoundItem is not Prescription summary)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            await RunSafeAsync(async () =>
            {
                ServiceResult<Prescription> result = await PrescriptionBLL.GetByIdAsync(summary.PrescriptionID);

                if (!result.Success || result.Data == null)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ServiceResult<Clinic> clinicResult = await PrescriptionBLL.GetClinicAsync();
                Clinic? clinic = clinicResult.Success ? clinicResult.Data : null;

                using var form = new PrescriptionDetailsForm(result.Data, _patient, clinic);
                form.ShowDialog(this);
            });
        }

        private void OnHistoryCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _gridHistory.Rows.Count) return;

            if (_gridHistory.Rows[e.RowIndex].DataBoundItem is not Prescription prescription) return;

            if (e.ColumnIndex == _colHistoryId.Index)
            {
                e.Value = prescription.PrescriptionID.ToString(Localization.FormatCulture);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colHistoryDate.Index)
            {
                e.Value = Localization.FormatDateTime(prescription.CreatedDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colHistoryItems.Index)
            {
                e.Value = prescription.ItemCount.ToString(Localization.FormatCulture);
                e.FormattingApplied = true;
            }
        }

        // ------------------------------------------------------------------
        //  Items
        // ------------------------------------------------------------------
        private void OnAddItemClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.PrescriptionsManage))
            {
                DenyAccess();
                return;
            }

            if (_patient == null)
            {
                ShowWarning(L.T("prescriptions.selectPatientFirst"));
                return;
            }

            using var form = new PrescriptionItemForm(_patient);
            if (form.ShowDialog(this) != DialogResult.OK || form.Item == null) return;

            _items.Add(form.Item);
            UpdateItemsCount();
            UpdateButtons();
        }

        private void OnEditItemClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.PrescriptionsManage))
            {
                DenyAccess();
                return;
            }

            if (_patient == null)
            {
                ShowWarning(L.T("prescriptions.selectPatientFirst"));
                return;
            }

            if (_gridItems.CurrentRow?.DataBoundItem is not PrescriptionItem item)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            using var form = new PrescriptionItemForm(_patient, item);
            if (form.ShowDialog(this) != DialogResult.OK || form.Item == null) return;

            int index = _items.IndexOf(item);
            if (index < 0) return;

            _items[index] = form.Item;
            UpdateItemsCount();
            UpdateButtons();
        }

        private void OnRemoveItemClick(object? sender, EventArgs e)
        {
            if (_gridItems.CurrentRow?.DataBoundItem is not PrescriptionItem item)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!Confirm(L.T("prescriptions.removeConfirm", item.MedicineName)))
                return;

            _items.Remove(item);
            UpdateItemsCount();
            UpdateButtons();
        }

        private void UpdateItemsCount()
        {
            _lblItemsCount.Text = _items.Count == 0
                ? L.T("prescriptions.itemsEmpty")
                : L.T("prescriptions.countLabel", _items.Count);
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            await SavePrescriptionAsync(false, false);
        }

        /// <summary>"Print A5" / "Print A4": saves the prescription, then previews it.</summary>
        private async System.Threading.Tasks.Task SaveAndPrintAsync(bool a4)
        {
            await SavePrescriptionAsync(true, a4);
        }

        /// <summary>
        /// Validates the editor, saves through the BLL, clears the editor, reloads
        /// the history and (optionally) opens the print preview.
        /// </summary>
        private async System.Threading.Tasks.Task SavePrescriptionAsync(bool print, bool a4)
        {
            if (!Can(Permission.PrescriptionsManage))
            {
                DenyAccess();
                return;
            }

            if (_patient == null)
            {
                ShowWarning(L.T("prescriptions.validation.patientRequired"));
                return;
            }

            if (_items.Count == 0)
            {
                ShowWarning(L.T("prescriptions.validation.itemRequired"));
                return;
            }

            var prescription = new Prescription
            {
                PatientID = _patient.PatientID,
                Diagnosis = string.IsNullOrWhiteSpace(_txtDiagnosis.Text) ? null : _txtDiagnosis.Text.Trim(),
                Notes = string.IsNullOrWhiteSpace(_txtNotes.Text) ? null : _txtNotes.Text.Trim()
            };

            foreach (PrescriptionItem item in _items)
                prescription.Items.Add(item);

            ServiceResult validation = PrescriptionBLL.Validate(prescription);
            if (!validation.Success)
            {
                ShowWarning(validation.Message);
                return;
            }

            await RunSafeAsync(async () =>
            {
                ServiceResult<Prescription> saved = await PrescriptionBLL.CreateAsync(prescription);

                if (!saved.Success || saved.Data == null)
                {
                    ShowWarning(saved.Message);
                    return;
                }

                _items.Clear();
                _txtDiagnosis.Text = string.Empty;
                _txtNotes.Text = string.Empty;
                UpdateItemsCount();
                UpdateButtons();

                await LoadHistoryAsync();

                ShowSuccess(L.T("prescriptions.saved"));

                bool showPreview = print || Confirm(L.T("prescriptions.printNow"));
                if (showPreview)
                    await PrintPrescriptionAsync(saved.Data, a4);

                // The prescription of this patient is finished: clear the search
                // box, the result list and the selection so the next prescription
                // starts from an empty screen (as requested).
                ClearPatientSelection(clearSearch: true);
            });
        }

        /// <summary>Opens the A5 / A4 preview of a saved prescription.</summary>
        private async System.Threading.Tasks.Task PrintPrescriptionAsync(Prescription prescription, bool a4)
        {
            if (_patient == null || prescription == null) return;

            ServiceResult<Clinic> clinicResult = await PrescriptionBLL.GetClinicAsync();

            if (!clinicResult.Success || clinicResult.Data == null)
            {
                ShowWarning(clinicResult.Message);
                return;
            }

            try
            {
                if (a4)
                    PrescriptionPrinter.PreviewA4(prescription, _patient, clinicResult.Data, this);
                else
                    PrescriptionPrinter.PreviewA5(prescription, _patient, clinicResult.Data, this);
            }
            catch (Exception ex)
            {
                Logger.Error("Printing the prescription " + prescription.PrescriptionID + " failed.", ex);
                ShowWarning(L.T("prescriptions.printFailed"));
            }
        }

        /// <summary>Reprints the prescription selected in the history (A5 preview).</summary>
        private async void OnReprintClick(object? sender, EventArgs e)
        {
            if (_gridHistory.CurrentRow?.DataBoundItem is not Prescription summary)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            await RunSafeAsync(async () =>
            {
                ServiceResult<Prescription> result = await PrescriptionBLL.GetByIdAsync(summary.PrescriptionID);

                if (!result.Success || result.Data == null)
                {
                    ShowWarning(result.Message);
                    return;
                }

                await PrintPrescriptionAsync(result.Data, false);
            });
        }

        // ------------------------------------------------------------------
        //  Buttons / localization
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool hasClinic = HasClinic;
            bool hasPatient = _patient != null;
            bool canManage = hasClinic && Can(Permission.PrescriptionsManage);

            bool hasItem = _gridItems.CurrentRow?.DataBoundItem is PrescriptionItem;

            _txtPatientSearch.Enabled = hasClinic;
            _lstPatientResults.Enabled = hasClinic;
            _btnClearPatient.Enabled = hasClinic && hasPatient;

            _btnAddItem.Enabled = canManage && hasPatient;
            _btnEditItem.Enabled = canManage && hasPatient && hasItem;
            _btnRemoveItem.Enabled = canManage && hasPatient && hasItem;

            _txtDiagnosis.Enabled = hasPatient;
            _txtNotes.Enabled = hasPatient;

            _btnSave.Enabled = canManage && hasPatient && _items.Count > 0;
            _btnPrintA5.Enabled = _btnSave.Enabled;
            _btnPrintA4.Enabled = _btnSave.Enabled;

            _gridItems.ReadOnly = true;
            _gridHistory.ReadOnly = true;

            _btnViewHistory.Enabled = _gridHistory.CurrentRow?.DataBoundItem is Prescription;
            _btnReprint.Enabled = _btnViewHistory.Enabled && hasPatient;
        }

        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("prescriptions.title");
            _lblNoClinic.Text = L.T("prescriptions.noClinic");

            _txtPatientSearch.PlaceholderText = L.T("prescriptions.searchPlaceholder");
            _btnClearPatient.Text = L.T("common.clear");

            _lblDiagnosisCaption.Text = L.T("prescriptions.diagnosis");
            _lblNotesCaption.Text = L.T("prescriptions.notes");
            _txtDiagnosis.PlaceholderText = L.T("prescriptions.diagnosisPlaceholder");
            _txtNotes.PlaceholderText = L.T("prescriptions.notesPlaceholder");

            _btnAddItem.Text = L.T("prescriptions.addItem");
            _btnEditItem.Text = L.T("common.edit");
            _btnRemoveItem.Text = L.T("prescriptions.removeItem");
            _btnSave.Text = L.T("prescriptions.save");
            _btnPrintA5.Text = L.T("prescriptions.printA5");
            _btnPrintA4.Text = L.T("prescriptions.printA4");

            _lblEditorHint.Text = L.T("prescriptions.allergyCheckHint");

            _lblHistoryTitle.Text = L.T("prescriptions.historyTitle");
            _lblHistoryHint.Text = L.T("prescriptions.historyHint");
            _btnViewHistory.Text = L.T("prescriptions.view");
            _btnReprint.Text = L.T("prescriptions.reprint");

            _colItemMedicine.HeaderText = L.T("prescriptions.medicine");
            _colItemDose.HeaderText = L.T("prescriptions.dose");
            _colItemFrequency.HeaderText = L.T("prescriptions.frequency");
            _colItemDuration.HeaderText = L.T("prescriptions.duration");
            _colItemInstructions.HeaderText = L.T("prescriptions.instructions");

            _colHistoryId.HeaderText = L.T("common.id");
            _colHistoryDate.HeaderText = L.T("prescriptions.date");
            _colHistoryDoctor.HeaderText = L.T("prescriptions.doctorName");
            _colHistoryDiagnosis.HeaderText = L.T("prescriptions.diagnosis");
            _colHistoryItems.HeaderText = L.T("prescriptions.itemCount");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in new[]
                     {
                         _lblNoClinic, _lblSelectedPatient, _lblAllergy, _lblChronic,
                         _lblEditorHint, _lblHistoryHint, _lblItemsCount
                     })
            {
                label.TextAlign = alignment;
            }

            UpdatePatientBanner();
            UpdateItemsCount();
            UiStyle.AlignNumberColumn(_colItemDose);
            _lblNoClinic.Visible = !HasClinic;

            _gridItems.Refresh();
            _gridHistory.Refresh();
        }

        private void OnPatientSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            _ = RunSafeAsync(LoadPatientsAsync);
        }

        // ------------------------------------------------------------------
        //  Factories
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
                Padding = new Padding(0, 0, 0, 2)
            };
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
