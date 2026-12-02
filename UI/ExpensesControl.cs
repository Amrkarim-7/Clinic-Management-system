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
    /// Expenses module (Doctor / SuperAdmin only).
    ///
    ///  - server-side infinite scroll (50 expenses per chunk) with an optional
    ///    date range (both pickers default to the current month) and a debounced
    ///    item-name search,
    ///  - the total of the filtered period is computed by SQL Server and shown
    ///    in a fixed footer (all pages, not only the loaded rows),
    ///  - add / edit through <see cref="ExpenseForm"/>, delete with a
    ///    confirmation; every rule (permissions, validation, audit log) lives in
    ///    <see cref="ExpenseBLL"/> and this screen never touches SQL.
    /// </summary>
    public sealed class ExpensesControl : BaseUserControl
    {
        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblDateFrom;
        private readonly Label _lblDateTo;
        private readonly DateTimePicker _dtpFrom;
        private readonly DateTimePicker _dtpTo;
        private readonly Button _btnThisMonth;
        private readonly Button _btnAllDates;
        private readonly TextBox _txtSearch;
        private readonly Button _btnRefresh;
        private readonly Button _btnAdd;
        private readonly Button _btnEdit;
        private readonly Button _btnDelete;
        private readonly DataGridView _grid;
        private readonly Label _lblTotal;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;
        private readonly System.Windows.Forms.Timer _searchTimer;

        private readonly DataGridViewTextBoxColumn _colDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colItem = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDescription = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colAmount = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colCreatedBy = new DataGridViewTextBoxColumn();

        private readonly GridBehavior<Expense> _behavior;

        private decimal _periodTotal;
        private int _totalVersion;
        private bool _updatingFilters;

        public ExpensesControl()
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

            // ---------------- Filters ----------------
            _lblDateFrom = new Label { AutoSize = true, Margin = new Padding(0, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDateFrom);

            _dtpFrom = CreateDatePicker(FirstDayOfMonth());
            _dtpFrom.ValueChanged += OnFilterChanged;

            _lblDateTo = new Label { AutoSize = true, Margin = new Padding(10, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDateTo);

            _dtpTo = CreateDatePicker(DateTime.Today);
            _dtpTo.ValueChanged += OnFilterChanged;

            _btnThisMonth = new RoundedButton { Text = L.T("expenses.thisMonth"), Width = 120, Margin = new Padding(10, 4, 6, 0) };
            UiStyle.StyleSecondaryButton(_btnThisMonth);
            _btnThisMonth.Click += OnThisMonthClick;

            _btnAllDates = new RoundedButton { Text = L.T("expenses.allDates"), Width = 120, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnAllDates);
            _btnAllDates.Click += OnAllDatesClick;

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 4);
            filterRow.Controls.Add(_lblDateFrom);
            filterRow.Controls.Add(_dtpFrom);
            filterRow.Controls.Add(_lblDateTo);
            filterRow.Controls.Add(_dtpTo);
            filterRow.Controls.Add(_btnThisMonth);
            filterRow.Controls.Add(_btnAllDates);

            _txtSearch = new TextBox { Width = 300, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            // No search button: the list filters live while typing (350 ms debounce)
            // and on Enter. Only the refresh action is kept.
            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            var searchRow = UiStyle.CreateToolbar();
            searchRow.Margin = new Padding(0, 0, 0, 6);
            searchRow.Controls.Add(_txtSearch);
            searchRow.Controls.Add(_btnRefresh);

            // ---------------- Actions ----------------
            _btnAdd = new RoundedButton { Text = L.T("expenses.add"), Width = 150 };
            UiStyle.StylePrimaryButton(_btnAdd);
            _btnAdd.Click += OnAddClick;

            _btnEdit = new RoundedButton { Text = L.T("common.edit"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnEdit);
            _btnEdit.Click += OnEditClick;

            _btnDelete = new RoundedButton { Text = L.T("expenses.delete"), Width = 140 };
            UiStyle.StyleDangerButton(_btnDelete);
            _btnDelete.Click += OnDeleteClick;

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 8);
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

            ConfigureColumn(_colDate, "ExpenseDate", 11);
            ConfigureColumn(_colItem, "ItemName", 24);
            ConfigureColumn(_colDescription, "Description", 36);
            ConfigureColumn(_colAmount, "Amount", 12);
            ConfigureColumn(_colCreatedBy, "CreatedByName", 14);

            UiStyle.CenterGridColumn(_colDate);
            UiStyle.MoneyGridColumn(_colAmount);

            _grid.Columns.AddRange(_colDate, _colItem, _colDescription, _colAmount, _colCreatedBy);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            // ---------------- Footer (period total + fixed count + loading text) ----------------
            _lblTotal = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                Margin = new Padding(0, 10, 18, 0)
            };

            _lblCount = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 10, 16, 0)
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
            footerRow.Controls.Add(_lblTotal);
            footerRow.Controls.Add(_lblCount);
            footerRow.Controls.Add(_lblLoadingMore);

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // no clinic
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // filters
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // search
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // actions
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // grid
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // footer

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(filterRow, 0, 2);
            root.Controls.Add(searchRow, 0, 3);
            root.Controls.Add(actionRow, 0, 4);
            root.Controls.Add(_grid, 0, 5);
            root.Controls.Add(footerRow, 0, 6);

            Controls.Add(root);

            // Shared infinite scroll (50-row chunks, no pager, fixed total count).
            _behavior = new GridBehavior<Expense>(
                _grid,
                page => ExpenseBLL.GetPageAsync(
                    SelectedDateFrom(), SelectedDateTo(), _txtSearch.Text, page),
                expense => expense.ExpenseID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += OnFirstPageLoaded;
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type item search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;

            UpdateTotalLabel();
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "expenses.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        private bool CanManage => HasClinic && Can(Permission.ExpensesManage);

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.ExpensesView))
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
        private async Task LoadDataAsync()
        {
            if (!HasClinic) return;
            await _behavior.ReloadAsync();
        }

        private async void OnFirstPageLoaded(object? sender, EventArgs e)
        {
            UpdateCountLabel();
            UpdateButtons();
            await RefreshTotalAsync();
        }

        /// <summary>SQL aggregate of the whole filtered period (all pages).</summary>
        private async Task RefreshTotalAsync()
        {
            if (!HasClinic) return;

            int version = ++_totalVersion;

            ServiceResult<decimal> totalResult = await ExpenseBLL.GetTotalAsync(
                SelectedDateFrom(), SelectedDateTo(), _txtSearch.Text);

            if (version != _totalVersion) return;
            if (IsDisposed || Disposing) return;

            if (totalResult.Success)
                _periodTotal = totalResult.Data;

            UpdateTotalLabel();
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = _behavior.TotalCount <= 0
                ? L.T("expenses.noExpenses")
                : L.T("grid.rowsCount", _behavior.TotalCount);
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

        private Expense? SelectedExpense()
        {
            return _behavior.SelectedItem;
        }

        // ------------------------------------------------------------------
        //  Filters
        // ------------------------------------------------------------------
        private DateTime? SelectedDateFrom() => _dtpFrom.Checked ? _dtpFrom.Value.Date : (DateTime?)null;

        private DateTime? SelectedDateTo() => _dtpTo.Checked ? _dtpTo.Value.Date : (DateTime?)null;

        private async void OnFilterChanged(object? sender, EventArgs e)
        {
            if (_updatingFilters) return;
            await ApplySearchAsync();
        }

        private async void OnThisMonthClick(object? sender, EventArgs e)
        {
            _updatingFilters = true;
            try
            {
                _dtpFrom.Value = FirstDayOfMonth();
                _dtpFrom.Checked = true;
                _dtpTo.Value = DateTime.Today;
                _dtpTo.Checked = true;
            }
            finally
            {
                _updatingFilters = false;
            }

            await ApplySearchAsync();
        }

        private async void OnAllDatesClick(object? sender, EventArgs e)
        {
            _updatingFilters = true;
            try
            {
                _dtpFrom.Checked = false;
                _dtpTo.Checked = false;
            }
            finally
            {
                _updatingFilters = false;
            }

            await ApplySearchAsync();
        }

        // ------------------------------------------------------------------
        //  Buttons
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool hasClinic = HasClinic;
            bool canManage = CanManage;
            bool hasExpense = SelectedExpense() != null;

            _btnAdd.Enabled = canManage;
            _btnEdit.Enabled = canManage && hasExpense;
            _btnDelete.Enabled = canManage && hasExpense;

            _btnAdd.Visible = canManage;
            _btnEdit.Visible = canManage;
            _btnDelete.Visible = canManage;

            _btnRefresh.Enabled = hasClinic;
            _txtSearch.Enabled = hasClinic;
            _dtpFrom.Enabled = hasClinic;
            _dtpTo.Enabled = hasClinic;
            _btnThisMonth.Enabled = hasClinic;
            _btnAllDates.Enabled = hasClinic;
        }

        private void UpdateTotalLabel()
        {
            _lblTotal.Text = L.T("expenses.totalForRange", Localization.FormatMoney(_periodTotal));
        }

        private async void OnAddClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.ExpensesManage))
            {
                DenyAccess();
                return;
            }

            if (!HasClinic)
            {
                ShowWarning(L.T("expenses.noClinic"));
                return;
            }

            using var form = new ExpenseForm();
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("expenses.saved"));
        }

        private async void OnEditClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.ExpensesManage))
            {
                DenyAccess();
                return;
            }

            Expense? expense = SelectedExpense();
            if (expense == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            using var form = new ExpenseForm(expense);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("expenses.saved"));
        }

        private async void OnDeleteClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.ExpensesManage))
            {
                DenyAccess();
                return;
            }

            Expense? expense = SelectedExpense();
            if (expense == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!Confirm(L.T("expenses.deleteConfirmName", expense.ItemName))) return;

            ServiceResult result = await ExpenseBLL.DeleteAsync(expense.ExpenseID);

            if (!result.Success)
            {
                ShowWarning(result.Message);
                return;
            }

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("expenses.deleted"));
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
            if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
            if (_grid.Rows[e.RowIndex].DataBoundItem is not Expense expense) return;

            if (e.ColumnIndex == _colDate.Index)
            {
                e.Value = Localization.FormatDate(expense.ExpenseDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colItem.Index)
            {
                e.Value = expense.ItemName;
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colDescription.Index)
            {
                e.Value = expense.Description ?? string.Empty;
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colAmount.Index)
            {
                e.Value = Localization.FormatMoney(expense.Amount);
                e.FormattingApplied = true;

                if (e.CellStyle != null)
                {
                    e.CellStyle.Font = UiStyle.BoldFont;
                    e.CellStyle.ForeColor = UiStyle.Maroon;
                }
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("expenses.title");
            _lblNoClinic.Text = L.T("expenses.noClinic");

            _lblDateFrom.Text = L.T("expenses.dateFrom");
            _lblDateTo.Text = L.T("expenses.dateTo");
            _btnThisMonth.Text = L.T("expenses.thisMonth");
            _btnAllDates.Text = L.T("expenses.allDates");

            _txtSearch.PlaceholderText = L.T("expenses.searchPlaceholder");
            _btnRefresh.Text = L.T("common.refresh");

            _btnAdd.Text = L.T("expenses.add");
            _btnEdit.Text = L.T("common.edit");
            _btnDelete.Text = L.T("expenses.delete");

            _colDate.HeaderText = L.T("expenses.date");
            _colItem.HeaderText = L.T("expenses.itemName");
            _colDescription.HeaderText = L.T("expenses.description");
            _colAmount.HeaderText = L.T("expenses.amount");
            _colCreatedBy.HeaderText = L.T("common.createdBy");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            _lblNoClinic.TextAlign = alignment;

            UiStyle.AlignNumberColumn(_colAmount);

            _lblNoClinic.Visible = !HasClinic;

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateCountLabel();
            UpdateTotalLabel();
            UpdateButtons();
            _grid.Refresh();
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        private static DateTime FirstDayOfMonth()
        {
            DateTime today = DateTime.Today;
            return new DateTime(today.Year, today.Month, 1);
        }

        private static DateTimePicker CreateDatePicker(DateTime value)
        {
            var picker = new DateTimePicker
            {
                Width = 150,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = Localization.DatePattern,
                ShowCheckBox = true,
                Checked = true,
                Value = value,
                Margin = new Padding(0, 4, 0, 0)
            };

            UiStyle.StyleTextBox(picker);
            return picker;
        }
    }
}
