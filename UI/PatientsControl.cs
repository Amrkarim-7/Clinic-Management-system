using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Patients module.
    ///
    ///  - DataGridView bound to SQL through <see cref="PatientBLL"/>,
    ///  - server-side paging (50 rows per chunk, OFFSET / FETCH in the DAL) loaded
    ///    as an infinite scroll list by the shared <see cref="GridBehavior{T}"/>:
    ///    scrolling near the end of the grid appends the next 50 rows without
    ///    resetting the scroll position or the selection,
    ///  - a debounced search by name / phone (parameterized LIKE); a new search
    ///    resets the list to the first chunk,
    ///  - row hover and a gentle selected-row tint come from the shared grid
    ///    behaviour (theme-driven, see <see cref="UiStyle.HoverRow"/>),
    ///  - add / edit dialog, read-only profile and soft delete (Doctor only),
    ///  - every rule (validation, clinic scoping, permissions, audit log) lives
    ///    in the BLL; this screen only displays localized messages.
    /// </summary>
    public sealed class PatientsControl : BaseUserControl
    {
        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly TextBox _txtSearch;
        private readonly Button _btnRefresh;
        private readonly Button _btnAdd;
        private readonly Button _btnEdit;
        private readonly Button _btnProfile;
        private readonly Button _btnDelete;
        private readonly DataGridView _grid;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;
        private readonly System.Windows.Forms.Timer _searchTimer;

        /// <summary>Shared infinite-scroll + row selection behaviour of the grid.</summary>
        private readonly GridBehavior<Patient> _behavior;

        private readonly DataGridViewTextBoxColumn _colNumber = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colAge = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colGender = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPhone = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colAddress = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colBmi = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colAllergies = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colCreated = new DataGridViewTextBoxColumn();

        public PatientsControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            // SuperAdmin accounts have no clinic: the module explains the situation
            // instead of showing an empty grid.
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

            _txtSearch = new TextBox { Width = 320, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            // No search button: the list filters live while typing (350 ms debounce)
            // and on Enter. Only the refresh action is kept.
            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await ApplySearchAsync();

            _btnAdd = new RoundedButton { Text = L.T("patients.add"), Width = 130 };
            UiStyle.StylePrimaryButton(_btnAdd);
            _btnAdd.Click += OnAddClick;

            _btnEdit = new RoundedButton { Text = L.T("patients.edit"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnEdit);
            _btnEdit.Click += OnEditClick;

            _btnProfile = new RoundedButton { Text = L.T("patients.profile"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnProfile);
            _btnProfile.Click += OnProfileClick;

            _btnDelete = new RoundedButton { Text = L.T("patients.delete"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnDelete);
            _btnDelete.Click += OnDeleteClick;

            var searchRow = UiStyle.CreateToolbar();
            searchRow.Margin = new Padding(0, 0, 0, 6);
            searchRow.Controls.Add(_txtSearch);
            searchRow.Controls.Add(_btnRefresh);

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 8);
            actionRow.Controls.Add(_btnAdd);
            actionRow.Controls.Add(_btnEdit);
            actionRow.Controls.Add(_btnProfile);
            actionRow.Controls.Add(_btnDelete);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            // The file number (PatientID) is always the first column of the grid.
            ConfigureColumn(_colNumber, "PatientNumber", 8);
            ConfigureColumn(_colName, "FullName", 22);
            ConfigureColumn(_colAge, "Age", 7);
            ConfigureColumn(_colGender, "Gender", 10);
            ConfigureColumn(_colPhone, "Phone", 14);
            ConfigureColumn(_colAddress, "Address", 21);
            ConfigureColumn(_colBmi, "Bmi", 8);
            ConfigureColumn(_colAllergies, "Allergies", 12);
            ConfigureColumn(_colCreated, "CreatedDate", 12);

            UiStyle.CenterGridColumn(_colNumber);
            UiStyle.CenterGridColumn(_colAge);
            UiStyle.CenterGridColumn(_colGender);
            UiStyle.CenterGridColumn(_colBmi);
            UiStyle.CenterGridColumn(_colCreated);

            _grid.Columns.AddRange(_colNumber, _colName, _colAge, _colGender, _colPhone,
                _colAddress, _colBmi, _colAllergies, _colCreated);

            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            // ---------------- Footer (fixed total count + subtle loading text) ----------------
            _lblCount = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(4, 10, 16, 0)
            };

            _lblLoadingMore = new Label
            {
                AutoSize = true,
                Visible = false,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(4, 12, 0, 0)
            };

            var footerRow = UiStyle.CreateToolbar();
            footerRow.Margin = new Padding(0, 8, 0, 0);
            footerRow.Controls.Add(_lblCount);
            footerRow.Controls.Add(_lblLoadingMore);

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
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(searchRow, 0, 2);
            root.Controls.Add(actionRow, 0, 3);
            root.Controls.Add(_grid, 0, 4);
            root.Controls.Add(footerRow, 0, 5);

            Controls.Add(root);

            // Shared infinite scroll (50-row chunks, no pager, fixed total count).
            _behavior = new GridBehavior<Patient>(
                _grid,
                page => PatientBLL.GetPageAsync(_txtSearch.Text, page),
                patient => patient.PatientID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += (_, _) =>
            {
                UpdateCountLabel();
                UpdateButtons();
            };
            _behavior.RowsAppended += (_, _) => UpdateCountLabel();
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "patients.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.PatientsView))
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

            await RunSafeAsync(LoadDataAsync);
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

        // ------------------------------------------------------------------
        //  Data
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads the FIRST chunk (page 1) of the current search and replaces the
        /// list. Used on open, on refresh and on every search change.
        /// </summary>
        private async Task LoadDataAsync()
        {
            if (!HasClinic) return;
            await _behavior.ReloadAsync();
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = _behavior.TotalCount <= 0
                ? L.T("patients.noPatients")
                : L.T("patients.totalCount", _behavior.TotalCount);
        }

        private void SetLoadingMore(bool loading)
        {
            _lblLoadingMore.Text = loading ? L.T("grid.loadingMore") : string.Empty;
            _lblLoadingMore.Visible = loading;
        }

        private async Task ApplySearchAsync()
        {
            _searchTimer.Stop();
            await RunSafeAsync(LoadDataAsync);
        }

        private Patient? SelectedPatient()
        {
            return _behavior.SelectedItem;
        }

        // ------------------------------------------------------------------
        //  Buttons
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool hasClinic = HasClinic;
            bool hasSelection = SelectedPatient() != null;

            _btnAdd.Enabled = hasClinic && Can(Permission.PatientsCreate);
            _btnEdit.Enabled = hasClinic && hasSelection && Can(Permission.PatientsEdit);
            _btnProfile.Enabled = hasClinic && hasSelection;
            _btnDelete.Enabled = hasClinic && hasSelection && Can(Permission.PatientsDelete);
            _btnDelete.Visible = Can(Permission.PatientsDelete);

            _btnRefresh.Enabled = hasClinic;
            _txtSearch.Enabled = hasClinic;
        }

        private async void OnAddClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.PatientsCreate))
            {
                DenyAccess();
                return;
            }

            using var form = new PatientForm(null);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("patients.saved"));
        }

        private async void OnEditClick(object? sender, EventArgs e)
        {
            Patient? patient = SelectedPatient();
            if (patient == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!Can(Permission.PatientsEdit))
            {
                DenyAccess();
                return;
            }

            using var form = new PatientForm(patient);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("patients.saved"));
        }

        private void OnProfileClick(object? sender, EventArgs e)
        {
            Patient? patient = SelectedPatient();
            if (patient == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            using var form = new PatientProfileForm(patient);
            form.ShowDialog(this);
        }

        private async void OnDeleteClick(object? sender, EventArgs e)
        {
            Patient? patient = SelectedPatient();
            if (patient == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!Can(Permission.PatientsDelete))
            {
                DenyAccess();
                return;
            }

            if (!Confirm(L.T("patients.deleteConfirm"), L.T("patients.deleteTitle")))
                return;

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await PatientBLL.DeleteAsync(patient.PatientID);
                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(result.Message);
                await LoadDataAsync();
            });
        }

        private void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            OnEditClick(sender, EventArgs.Empty);
        }

        // ------------------------------------------------------------------
        //  Search
        // ------------------------------------------------------------------
        private void OnSearchTextChanged(object? sender, EventArgs e)
        {
            // Debounce: restart the timer on every keystroke; only the last
            // keystroke (350 ms later) triggers the query.
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await ApplySearchAsync();
        }

        private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            await ApplySearchAsync();
        }

        // ------------------------------------------------------------------
        //  Grid helpers
        // ------------------------------------------------------------------
        private static void ConfigureColumn(DataGridViewTextBoxColumn column, string property, int fillWeight)
        {
            column.DataPropertyName = property;
            column.Name = property;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.FillWeight = fillWeight;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.ReadOnly = true;
        }

        private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null) return;

            if (e.ColumnIndex == _colGender.Index && e.Value is string gender)
            {
                e.Value = L.T(string.Equals(gender, "Female", StringComparison.OrdinalIgnoreCase)
                    ? "common.female"
                    : "common.male");
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colBmi.Index && e.Value is decimal bmi)
            {
                e.Value = bmi.ToString("0.0", Localization.FormatCulture);
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colCreated.Index && e.Value is DateTime created)
            {
                e.Value = Localization.FormatDate(created);
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colAllergies.Index && e.RowIndex >= 0)
            {
                Patient? patient = _grid.Rows[e.RowIndex].DataBoundItem as Patient;
                if (patient != null && patient.HasAllergies && e.CellStyle != null)
                {
                    e.CellStyle.ForeColor = UiStyle.Danger;
                    e.CellStyle.Font = UiStyle.BoldFont;
                }
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("patients.title");
            _lblNoClinic.Text = L.T("patients.noClinic");
            _txtSearch.PlaceholderText = L.T("patients.searchPlaceholder");

            _btnRefresh.Text = L.T("common.refresh");
            _btnAdd.Text = L.T("patients.add");
            _btnEdit.Text = L.T("patients.edit");
            _btnProfile.Text = L.T("patients.profile");
            _btnDelete.Text = L.T("patients.delete");

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            _colNumber.HeaderText = L.T("patients.fileNumber");
            _colName.HeaderText = L.T("patients.fullName");
            _colAge.HeaderText = L.T("patients.age");
            _colGender.HeaderText = L.T("patients.gender");
            _colPhone.HeaderText = L.T("patients.phone");
            _colAddress.HeaderText = L.T("patients.address");
            _colBmi.HeaderText = L.T("patients.bmi");
            _colAllergies.HeaderText = L.T("patients.allergies");
            _colCreated.HeaderText = L.T("patients.createdDate");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            _lblNoClinic.TextAlign = alignment;

            _lblNoClinic.Visible = !HasClinic;

            UpdateCountLabel();
            UpdateButtons();
            _grid.Refresh();
        }
    }
}
