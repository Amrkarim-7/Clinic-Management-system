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
    /// Audit log viewer (SuperAdmin / Doctor).
    ///
    ///  - server-side infinite scroll (100 entries per chunk, the BLL page size)
    ///    with optional from / to dates, an action filter filled from the log
    ///    itself and a debounced search over user, action, table and details,
    ///  - a clinic user only ever sees the entries of his clinic; a SuperAdmin
    ///    (no clinic) sees the whole log and an extra "Clinic" column,
    ///  - the action names stored in the database are translated through the
    ///    localization dictionary (unknown actions are shown as stored).
    ///
    /// All SQL lives in <see cref="ClinicManagement.DAL.AuditLogDAL"/> and all
    /// rules in <see cref="AuditBLL"/>.
    /// </summary>
    public sealed class AuditLogControl : BaseUserControl
    {
        private readonly Label _lblTitle;
        private readonly Label _lblDateFrom;
        private readonly Label _lblDateTo;
        private readonly Label _lblAction;
        private readonly Label _lblHint;
        private readonly DateTimePicker _dtpFrom;
        private readonly DateTimePicker _dtpTo;
        private readonly ComboBox _cmbAction;
        private readonly TextBox _txtSearch;
        private readonly Button _btnRefresh;
        private readonly Button _btnAllDates;
        private readonly DataGridView _grid;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;
        private readonly System.Windows.Forms.Timer _searchTimer;

        private readonly DataGridViewTextBoxColumn _colDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colUser = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colAction = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colTable = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colRecord = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDetails = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colClinic = new DataGridViewTextBoxColumn();

        private readonly List<string> _actions = new List<string>();
        private readonly GridBehavior<AuditLogEntry> _behavior;

        private bool _rebuildingCombo;

        public AuditLogControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            // ---------------- Filters ----------------
            _lblDateFrom = new Label { AutoSize = true, Margin = new Padding(0, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDateFrom);

            _dtpFrom = CreateDatePicker(DateTime.Today.AddDays(-30));
            _dtpFrom.ValueChanged += OnFilterChanged;

            _lblDateTo = new Label { AutoSize = true, Margin = new Padding(10, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDateTo);

            _dtpTo = CreateDatePicker(DateTime.Today);
            _dtpTo.ValueChanged += OnFilterChanged;

            _btnAllDates = new RoundedButton { Text = L.T("expenses.allDates"), Width = 120, Margin = new Padding(10, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnAllDates);
            _btnAllDates.Click += OnAllDatesClick;

            _lblAction = new Label { AutoSize = true, Margin = new Padding(16, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblAction);

            _cmbAction = new ComboBox
            {
                Width = 230,
                DropDownStyle = ComboBoxStyle.DropDownList,
                Margin = new Padding(0, 4, 0, 0)
            };
            UiStyle.StyleTextBox(_cmbAction);
            _cmbAction.SelectedIndexChanged += OnFilterChanged;

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 4);
            filterRow.Controls.Add(_lblDateFrom);
            filterRow.Controls.Add(_dtpFrom);
            filterRow.Controls.Add(_lblDateTo);
            filterRow.Controls.Add(_dtpTo);
            filterRow.Controls.Add(_btnAllDates);
            filterRow.Controls.Add(_lblAction);
            filterRow.Controls.Add(_cmbAction);

            _txtSearch = new TextBox { Width = 340, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            // No search button: the list filters live while typing (350 ms debounce)
            // and on Enter. Only the refresh action is kept.
            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            var searchRow = UiStyle.CreateToolbar();
            searchRow.Margin = new Padding(0, 0, 0, 2);
            searchRow.Controls.Add(_txtSearch);
            searchRow.Controls.Add(_btnRefresh);

            _lblHint = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 6) };
            UiStyle.StyleHintLabel(_lblHint);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colDate, "LogDate", 16);
            ConfigureColumn(_colUser, "Username", 12);
            ConfigureColumn(_colAction, "Action", 18);
            ConfigureColumn(_colTable, "TableName", 12);
            ConfigureColumn(_colRecord, "RecordID", 8);
            ConfigureColumn(_colDetails, "Details", 34);
            ConfigureColumn(_colClinic, "ClinicName", 13);

            UiStyle.CenterGridColumn(_colRecord);

            _grid.Columns.AddRange(_colDate, _colUser, _colAction, _colTable, _colRecord, _colDetails, _colClinic);
            _grid.CellFormatting += OnGridCellFormatting;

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
                RowCount = 5,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // filters
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // search
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // grid
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // footer

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(filterRow, 0, 1);
            root.Controls.Add(searchRow, 0, 2);
            root.Controls.Add(_grid, 0, 3);
            root.Controls.Add(footerRow, 0, 4);

            Controls.Add(root);

            // The clinic column only makes sense for the SuperAdmin (whole log).
            _colClinic.Visible = Session.IsSuperAdmin;

            // Shared infinite scroll (100-row chunks = AuditBLL.PageSize).
            _behavior = new GridBehavior<AuditLogEntry>(
                _grid,
                page => AuditBLL.GetPageAsync(
                    SelectedDateFrom(), SelectedDateTo(), SelectedAction(), _txtSearch.Text, page),
                entry => entry.LogID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += (_, _) =>
            {
                UpdateCountLabel();
                UpdateButtons();
            };
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "audit.title";

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.AuditLogView))
            {
                DenyAccess();
                UpdateButtons();
                return;
            }

            await RunSafeAsync(LoadActionsAsync);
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
        private async Task LoadActionsAsync()
        {
            ServiceResult<List<string>> result = await AuditBLL.GetActionsAsync();
            if (IsDisposed || Disposing) return;

            if (!result.Success)
            {
                ShowWarning(result.Message);
                return;
            }

            _actions.Clear();
            _actions.AddRange(result.Data ?? new List<string>());

            RebuildActionCombo(SelectedAction());
        }

        private async Task LoadDataAsync()
        {
            await _behavior.ReloadAsync();
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = _behavior.TotalCount <= 0
                ? L.T("audit.noEntries")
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

        // ------------------------------------------------------------------
        //  Filters
        // ------------------------------------------------------------------
        private DateTime? SelectedDateFrom() => _dtpFrom.Checked ? _dtpFrom.Value.Date : (DateTime?)null;

        private DateTime? SelectedDateTo() => _dtpTo.Checked ? _dtpTo.Value.Date : (DateTime?)null;

        /// <summary>Selected action of the combo (null = all actions).</summary>
        private string? SelectedAction()
        {
            return _cmbAction.SelectedItem is ActionOption option ? option.Value : null;
        }

        private async void OnFilterChanged(object? sender, EventArgs e)
        {
            if (_rebuildingCombo) return;
            await ApplySearchAsync();
        }

        private async void OnAllDatesClick(object? sender, EventArgs e)
        {
            _dtpFrom.Checked = false;
            _dtpTo.Checked = false;

            await ApplySearchAsync();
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
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>
        /// Rebuilds the action combo: "All actions" plus the actions found in the
        /// log, translated with the current language.
        /// </summary>
        private void RebuildActionCombo(string? selected)
        {
            _rebuildingCombo = true;
            _cmbAction.BeginUpdate();
            try
            {
                _cmbAction.Items.Clear();
                _cmbAction.Items.Add(new ActionOption(null, L.T("audit.allActions")));

                foreach (string action in _actions)
                    _cmbAction.Items.Add(new ActionOption(action, AuditBLL.GetActionDisplayName(action)));

                int index = 0;
                if (!string.IsNullOrWhiteSpace(selected))
                {
                    for (int i = 1; i < _cmbAction.Items.Count; i++)
                    {
                        if (_cmbAction.Items[i] is ActionOption option &&
                            string.Equals(option.Value, selected, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                }

                _cmbAction.SelectedIndex = index;
            }
            finally
            {
                _cmbAction.EndUpdate();
                _rebuildingCombo = false;
            }
        }

        private void UpdateButtons()
        {
            bool canLoad = Can(Permission.AuditLogView);

            _btnRefresh.Enabled = canLoad;
            _txtSearch.Enabled = canLoad;
            _dtpFrom.Enabled = canLoad;
            _dtpTo.Enabled = canLoad;
            _btnAllDates.Enabled = canLoad;
            _cmbAction.Enabled = canLoad;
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
            if (_grid.Rows[e.RowIndex].DataBoundItem is not AuditLogEntry entry) return;

            if (e.ColumnIndex == _colDate.Index)
            {
                e.Value = Localization.FormatDateTime(entry.LogDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colUser.Index)
            {
                e.Value = string.IsNullOrWhiteSpace(entry.Username) ? L.T("audit.system") : entry.Username;
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colAction.Index)
            {
                e.Value = AuditBLL.GetActionDisplayName(entry.Action);
                e.FormattingApplied = true;

                if (e.CellStyle != null)
                {
                    e.CellStyle.Font = UiStyle.BoldFont;
                    e.CellStyle.ForeColor = UiStyle.Maroon;
                }
            }
            else if (e.ColumnIndex == _colTable.Index)
            {
                e.Value = entry.TableName ?? string.Empty;
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colRecord.Index)
            {
                e.Value = entry.RecordID.HasValue
                    ? entry.RecordID.Value.ToString(Localization.FormatCulture)
                    : string.Empty;
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colDetails.Index)
            {
                e.Value = entry.Details ?? string.Empty;
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colClinic.Index)
            {
                e.Value = entry.ClinicName ?? string.Empty;
                e.FormattingApplied = true;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("audit.title");

            _lblDateFrom.Text = L.T("audit.dateFrom");
            _lblDateTo.Text = L.T("audit.dateTo");
            _lblAction.Text = L.T("audit.action");
            _btnAllDates.Text = L.T("expenses.allDates");

            _txtSearch.PlaceholderText = L.T("audit.searchPlaceholder");
            _btnRefresh.Text = L.T("common.refresh");
            _lblHint.Text = L.T("audit.filterHint");

            _colDate.HeaderText = L.T("audit.date");
            _colUser.HeaderText = L.T("audit.user");
            _colAction.HeaderText = L.T("audit.action");
            _colTable.HeaderText = L.T("audit.table");
            _colRecord.HeaderText = L.T("audit.recordNumber");
            _colDetails.HeaderText = L.T("audit.details");
            _colClinic.HeaderText = L.T("common.clinic");

            _colClinic.Visible = Session.IsSuperAdmin;

            // Re-translate the action filter (and the "All actions" entry).
            RebuildActionCombo(SelectedAction());

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateCountLabel();
            UpdateButtons();
            _grid.Refresh();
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

        /// <summary>One entry of the action filter combo (null value = all actions).</summary>
        private sealed class ActionOption
        {
            public ActionOption(string? value, string text)
            {
                Value = value;
                Text = text;
            }

            public string? Value { get; }

            public string Text { get; }

            public override string ToString() => Text;
        }
    }
}
