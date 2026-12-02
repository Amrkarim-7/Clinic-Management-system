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
    /// Clinics administration screen (SuperAdmin only).
    ///
    /// Grid + toolbar. All SQL and validation live in <see cref="ClinicBLL"/>.
    ///
    /// The list comes from <see cref="ClinicBLL.GetAllAsync"/> (no SQL paging); it
    /// is chunked in memory by the shared <see cref="GridBehavior{T}"/> so this
    /// screen uses the same infinite scroll as the other modules without
    /// changing the BLL.
    /// </summary>
    public sealed class ClinicsControl : BaseUserControl
    {
        private readonly Label _lblTitle;
        private readonly TextBox _txtSearch;
        private readonly Button _btnAdd;
        private readonly Button _btnEdit;
        private readonly Button _btnToggle;
        private readonly Button _btnRefresh;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;
        private readonly DataGridView _grid;

        private readonly DataGridViewTextBoxColumn _colName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colAddress = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPhone = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colLogo = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colActive = new DataGridViewTextBoxColumn();

        private readonly GridBehavior<Clinic> _behavior;

        /// <summary>Debounce timer of the as-you-type search (350 ms).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        public ClinicsControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            _txtSearch = new TextBox
            {
                Width = 220,
                Margin = new Padding(0, 6, 8, 0)
            };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            _btnAdd = new RoundedButton { Text = L.T("clinics.add"), Width = 120 };
            UiStyle.StylePrimaryButton(_btnAdd);
            _btnAdd.Click += OnAddClick;

            _btnEdit = new RoundedButton { Text = L.T("clinics.edit"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnEdit);
            _btnEdit.Click += OnEditClick;

            _btnToggle = new RoundedButton { Text = L.T("clinics.deactivate"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnToggle);
            _btnToggle.Click += OnToggleClick;

            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 100 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            _lblCount = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleRight,
                Margin = new Padding(8, 0, 0, 0)
            };

            var toolbar = UiStyle.CreateToolbar();
            toolbar.Margin = new Padding(0, 0, 0, 8);
            toolbar.Controls.Add(_txtSearch);
            toolbar.Controls.Add(_btnAdd);
            toolbar.Controls.Add(_btnEdit);
            toolbar.Controls.Add(_btnToggle);
            toolbar.Controls.Add(_btnRefresh);

            // Title on one side, row counter on the other.
            var titleRow = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                AutoSize = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 4)
            };
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            titleRow.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));
            titleRow.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            titleRow.Controls.Add(_lblTitle, 0, 0);
            titleRow.Controls.Add(_lblCount, 1, 0);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colName, "ClinicName", 22);
            ConfigureColumn(_colAddress, "Address", 30);
            ConfigureColumn(_colPhone, "Phone", 15);
            ConfigureColumn(_colLogo, "LogoPath", 20);
            ConfigureColumn(_colActive, "IsActive", 12);
            UiStyle.CenterGridColumn(_colActive);

            _grid.Columns.AddRange(_colName, _colAddress, _colPhone, _colLogo, _colActive);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.SelectionChanged += (_, _) => UpdateToggleButton();

            // Subtle footer text shown only while the next chunk is loading.
            _lblLoadingMore = new Label
            {
                AutoSize = true,
                Visible = false,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(4, 6, 0, 0)
            };

            var footerRow = UiStyle.CreateToolbar();
            footerRow.Margin = new Padding(0, 6, 0, 0);
            footerRow.Controls.Add(_lblLoadingMore);

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(titleRow, 0, 0);
            root.Controls.Add(toolbar, 0, 1);
            root.Controls.Add(_grid, 0, 2);
            root.Controls.Add(footerRow, 0, 3);

            Controls.Add(root);

            // The BLL returns the whole (small) clinic list; the shared behaviour
            // chunks it in memory, 50 rows at a time.
            _behavior = new GridBehavior<Clinic>(
                _grid,
                LoadAllClinicsAsync,
                clinic => clinic.ClinicID,
                ShowWarning,
                UpdateToggleButton,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += (_, _) =>
            {
                UpdateCountLabel();
                UpdateToggleButton();
            };
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "clinics.title";

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            _btnAdd.Enabled = Can(Permission.ClinicsManage);
            _btnEdit.Enabled = Can(Permission.ClinicsManage);
            _btnToggle.Enabled = Can(Permission.ClinicsManage);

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
        private async Task<ServiceResult<List<Clinic>>> LoadAllClinicsAsync()
        {
            return await ClinicBLL.GetAllAsync(_txtSearch.Text);
        }

        private async Task LoadDataAsync()
        {
            await _behavior.ReloadAsync();
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = _behavior.TotalCount <= 0
                ? L.T("clinics.noClinics")
                : L.T("grid.rowsCount", _behavior.TotalCount);
        }

        private void SetLoadingMore(bool loading)
        {
            _lblLoadingMore.Text = loading ? L.T("grid.loadingMore") : string.Empty;
            _lblLoadingMore.Visible = loading;
        }

        private Clinic? SelectedClinic()
        {
            return _behavior.SelectedItem;
        }

        private void UpdateToggleButton()
        {
            Clinic? clinic = SelectedClinic();
            _btnToggle.Text = clinic != null && clinic.IsActive
                ? L.T("clinics.deactivate")
                : L.T("clinics.activate");
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private async void OnAddClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.ClinicsManage))
            {
                DenyAccess();
                return;
            }

            using var form = new ClinicEditForm(null);
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                await RunSafeAsync(LoadDataAsync, L.T("clinics.saved"));
            }
        }

        private async void OnEditClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.ClinicsManage))
            {
                DenyAccess();
                return;
            }

            Clinic? clinic = SelectedClinic();
            if (clinic == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            using var form = new ClinicEditForm(clinic);
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                await RunSafeAsync(LoadDataAsync, L.T("clinics.saved"));
            }
        }

        private async void OnToggleClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.ClinicsManage))
            {
                DenyAccess();
                return;
            }

            Clinic? clinic = SelectedClinic();
            if (clinic == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            bool activate = !clinic.IsActive;

            if (!activate && !Confirm(L.T("clinics.deleteConfirm")))
                return;

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await ClinicBLL.SetActiveAsync(clinic.ClinicID, activate);
                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(result.Message);
                await LoadDataAsync();
            });
        }

        private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            await RunSafeAsync(LoadDataAsync);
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
            await RunSafeAsync(LoadDataAsync);
        }

        private void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            OnEditClick(sender, EventArgs.Empty);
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
            if (e.ColumnIndex != _colActive.Index || e.Value == null) return;

            if (e.Value is bool active)
            {
                e.Value = L.T(active ? "common.active" : "common.inactive");
                e.FormattingApplied = true;
                if (e.CellStyle != null)
                    e.CellStyle.ForeColor = active ? UiStyle.Success : UiStyle.TextMuted;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("clinics.title");
            _txtSearch.PlaceholderText = L.T("common.searchPlaceholder");
            _btnAdd.Text = L.T("clinics.add");
            _btnEdit.Text = L.T("clinics.edit");
            _btnRefresh.Text = L.T("common.refresh");

            _colName.HeaderText = L.T("clinics.name");
            _colAddress.HeaderText = L.T("clinics.address");
            _colPhone.HeaderText = L.T("clinics.phone");
            _colLogo.HeaderText = L.T("clinics.logo");
            _colActive.HeaderText = L.T("clinics.isActive");

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateCountLabel();
            UpdateToggleButton();
            _grid.Refresh();
        }
    }
}
