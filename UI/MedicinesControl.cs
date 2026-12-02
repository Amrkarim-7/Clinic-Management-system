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
    /// Medicine dictionary module (dbo.EgyptianMedicines).
    ///
    ///  - server-side infinite scroll (50 rows per chunk) and a debounced search
    ///    on both trade names, the active ingredient and the form,
    ///  - add / edit / delete through <see cref="MedicineForm"/>,
    ///  - all rules (permissions, validation, duplicate name, audit log) live in
    ///    <see cref="MedicineBLL"/>; this screen never touches SQL.
    ///
    /// The catalogue is global (one row set shared by every clinic), so no clinic
    /// filter is applied and a SuperAdmin can use the screen too.
    /// </summary>
    public sealed class MedicinesControl : BaseUserControl
    {
        private readonly Label _lblTitle;
        private readonly Label _lblHint;

        private readonly TextBox _txtSearch;
        private readonly Button _btnRefresh;

        private readonly Button _btnAdd;
        private readonly Button _btnEdit;
        private readonly Button _btnDelete;

        private readonly DataGridView _grid;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;

        private readonly DataGridViewTextBoxColumn _colId = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colNameEn = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colNameAr = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colIngredient = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colForm = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colStrength = new DataGridViewTextBoxColumn();

        private readonly System.Windows.Forms.Timer _searchTimer;
        private readonly GridBehavior<Medicine> _behavior;

        public MedicinesControl()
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
                Margin = new Padding(0, 0, 0, 8)
            };

            // ---------------- Search ----------------
            _txtSearch = new TextBox { Width = 340, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            // No search button: the dictionary filters live while typing (350 ms
            // debounce) and on Enter. Only the refresh action is kept.
            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 100, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            var searchRow = UiStyle.CreateToolbar();
            searchRow.Margin = new Padding(0, 0, 0, 4);
            searchRow.Controls.Add(_txtSearch);
            searchRow.Controls.Add(_btnRefresh);

            // ---------------- Actions ----------------
            _btnAdd = new RoundedButton { Text = L.T("medicines.add"), Width = 150, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StylePrimaryButton(_btnAdd);
            _btnAdd.Click += OnAddClick;

            _btnEdit = new RoundedButton { Text = L.T("common.edit"), Width = 110, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleSecondaryButton(_btnEdit);
            _btnEdit.Click += OnEditClick;

            _btnDelete = new RoundedButton { Text = L.T("medicines.delete"), Width = 140, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnDelete);
            _btnDelete.Click += OnDeleteClick;

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 4);
            actionRow.Controls.Add(_btnAdd);
            actionRow.Controls.Add(_btnEdit);
            actionRow.Controls.Add(_btnDelete);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colId, "MedicineID", 7);
            ConfigureColumn(_colNameEn, "TradeNameEn", 24);
            ConfigureColumn(_colNameAr, "TradeNameAr", 22);
            ConfigureColumn(_colIngredient, "ActiveIngredient", 22);
            ConfigureColumn(_colForm, "Form", 12);
            ConfigureColumn(_colStrength, "Strength", 13);
            UiStyle.CenterGridColumn(_colId);

            _grid.Columns.AddRange(_colId, _colNameEn, _colNameAr, _colIngredient, _colForm, _colStrength);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += (_, e) =>
            {
                if (e.RowIndex >= 0) OnEditClick(this, EventArgs.Empty);
            };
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
            root.Controls.Add(_lblHint, 0, 1);
            root.Controls.Add(searchRow, 0, 2);
            root.Controls.Add(actionRow, 0, 3);
            root.Controls.Add(_grid, 0, 4);
            root.Controls.Add(footerRow, 0, 5);

            Controls.Add(root);

            // Shared infinite scroll (50-row chunks, no pager, fixed total count).
            _behavior = new GridBehavior<Medicine>(
                _grid,
                page => MedicineBLL.GetPageAsync(_txtSearch.Text, page),
                medicine => medicine.MedicineID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += (_, _) =>
            {
                UpdateCountLabel();
                UpdateButtons();
            };
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;

            UpdateButtons();
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "medicines.title";

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.MedicinesView))
            {
                DenyAccess();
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
        private async Task LoadDataAsync()
        {
            if (!Can(Permission.MedicinesView)) return;

            SetInputsEnabled(false);
            try
            {
                await _behavior.ReloadAsync();
            }
            finally
            {
                SetInputsEnabled(true);
                UpdateButtons();
            }
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = L.T("medicines.totalCount", _behavior.TotalCount);
        }

        private void SetLoadingMore(bool loading)
        {
            _lblLoadingMore.Text = loading ? L.T("grid.loadingMore") : string.Empty;
            _lblLoadingMore.Visible = loading;
        }

        private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
            if (_grid.Rows[e.RowIndex].DataBoundItem is not Medicine) return;

            if (e.ColumnIndex == _colId.Index)
            {
                e.Value = e.Value?.ToString();
                e.FormattingApplied = true;
            }
        }

        // ------------------------------------------------------------------
        //  Search
        // ------------------------------------------------------------------
        private void OnSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private void OnSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _ = RunSafeAsync(LoadDataAsync);
        }

        private void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            _ = RunSafeAsync(LoadDataAsync);
        }

        // ------------------------------------------------------------------
        //  Add / edit / delete
        // ------------------------------------------------------------------
        private void OnAddClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.MedicinesManage))
            {
                DenyAccess();
                return;
            }

            using var form = new MedicineForm();
            if (form.ShowDialog(this) != DialogResult.OK) return;

            ShowSuccess(L.T("medicines.saved"));
            _ = RunSafeAsync(LoadDataAsync);
        }

        private void OnEditClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.MedicinesManage))
            {
                DenyAccess();
                return;
            }

            if (_grid.CurrentRow?.DataBoundItem is not Medicine medicine)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            using var form = new MedicineForm(medicine);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            ShowSuccess(L.T("medicines.saved"));
            _ = RunSafeAsync(LoadDataAsync);
        }

        private async void OnDeleteClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.MedicinesManage))
            {
                DenyAccess();
                return;
            }

            if (_grid.CurrentRow?.DataBoundItem is not Medicine medicine)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            string message = L.T("medicines.deleteConfirmName", medicine.TradeNameEn);
            if (!Confirm(message)) return;

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await MedicineBLL.DeleteAsync(medicine.MedicineID);

                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(L.T("medicines.deleted"));
                await LoadDataAsync();
            });
        }

        // ------------------------------------------------------------------
        //  Buttons / localization
        // ------------------------------------------------------------------
        private void SetInputsEnabled(bool enabled)
        {
            _grid.Enabled = enabled;
            _txtSearch.Enabled = enabled;
            _btnRefresh.Enabled = enabled;
            UseWaitCursor = !enabled;
        }

        private void UpdateButtons()
        {
            bool canManage = Can(Permission.MedicinesManage);
            bool hasRow = _grid.CurrentRow?.DataBoundItem is Medicine;

            _btnAdd.Enabled = canManage;
            _btnEdit.Enabled = canManage && hasRow;
            _btnDelete.Enabled = canManage && hasRow;

            _grid.ReadOnly = true;
        }

        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("medicines.title");
            _lblHint.Text = L.T("medicines.sharedHint");

            _txtSearch.PlaceholderText = L.T("medicines.searchPlaceholder");
            _btnRefresh.Text = L.T("common.refresh");

            _btnAdd.Text = L.T("medicines.add");
            _btnEdit.Text = L.T("common.edit");
            _btnDelete.Text = L.T("medicines.delete");

            _colId.HeaderText = L.T("common.id");
            _colNameEn.HeaderText = L.T("medicines.tradeNameEn");
            _colNameAr.HeaderText = L.T("medicines.tradeNameAr");
            _colIngredient.HeaderText = L.T("medicines.activeIngredient");
            _colForm.HeaderText = L.T("medicines.form");
            _colStrength.HeaderText = L.T("medicines.strength");

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateCountLabel();
            UpdateButtons();
            _grid.Refresh();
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
