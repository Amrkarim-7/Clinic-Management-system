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
    /// Billing module (invoices of the current clinic).
    ///
    ///  - server-side infinite-scroll grid (50 invoices per chunk) with a queue-date
    ///    range (two optional checkable date pickers, both default to today),
    ///    payment status, payment method and a debounced patient name / phone search,
    ///  - a fixed totals bar (invoice count, total, paid, remaining) fed by a
    ///    separate SQL aggregate over the WHOLE filtered set, never by the rows
    ///    that happen to be loaded,
    ///  - "Create Invoice" opens <see cref="InvoiceForm"/>, "Pay" opens
    ///    <see cref="PaymentForm"/>, "Cancel" opens <see cref="CancelInvoiceForm"/>,
    ///  - A4 / 80 mm printing goes through <see cref="InvoicePrinter"/> (a preview
    ///    is shown so the user can pick the printer),
    ///  - rows are color-coded by payment status (<see cref="InvoiceVisuals"/>),
    ///  - every rule (amounts, payments, cancellation, permissions, audit log)
    ///    lives in <see cref="InvoiceBLL"/>; this screen never touches SQL.
    /// </summary>
    public sealed class BillingControl : BaseUserControl
    {
        /// <summary>Entry of the payment status filter ("All statuses" has Value = null).</summary>
        private sealed class StatusFilter
        {
            public string? Value { get; init; }
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        /// <summary>Entry of the payment method filter ("All methods" has Value = null).</summary>
        private sealed class MethodFilter
        {
            public string? Value { get; init; }
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblDateFrom;
        private readonly Label _lblDateTo;
        private readonly Label _lblDateHint;
        private readonly DateTimePicker _dtpFrom;
        private readonly DateTimePicker _dtpTo;
        private readonly Button _btnToday;
        private readonly ComboBox _cboStatus;
        private readonly ComboBox _cboMethod;
        private readonly TextBox _txtSearch;
        private readonly Button _btnRefresh;
        private readonly Button _btnNew;
        private readonly Button _btnPay;
        private readonly Button _btnCancel;
        private readonly Button _btnPrintA4;
        private readonly Button _btnPrintThermal;
        private readonly DataGridView _grid;

        // Fixed totals bar (whole filtered set, SQL aggregate).
        private readonly Label _lblSummaryCount;
        private readonly Label _lblSummaryTotal;
        private readonly Label _lblSummaryPaid;
        private readonly Label _lblSummaryRemaining;
        private readonly Label _lblLoadingMore;
        private readonly System.Windows.Forms.Timer _searchTimer;

        private readonly DataGridViewTextBoxColumn _colInvoiceNo = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colInvoiceDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colQueueDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colQueueNo = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPatient = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colTotal = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPaid = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colRemaining = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colStatus = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colMethod = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colCreatedBy = new DataGridViewTextBoxColumn();

        private readonly GridBehavior<Invoice> _behavior;

        private InvoiceTotals _totals = new InvoiceTotals();
        private int _totalsVersion;
        private bool _updatingFilters;

        public BillingControl()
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

            _dtpFrom = CreateDatePicker();
            _dtpFrom.ValueChanged += OnFilterChanged;

            _lblDateTo = new Label { AutoSize = true, Margin = new Padding(10, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDateTo);

            _dtpTo = CreateDatePicker();
            _dtpTo.ValueChanged += OnFilterChanged;

            _btnToday = new RoundedButton { Text = L.T("common.today"), Width = 100, Margin = new Padding(10, 4, 10, 0) };
            UiStyle.StyleSecondaryButton(_btnToday);
            _btnToday.Click += OnTodayClick;

            _cboStatus = new ComboBox { Width = 180, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleTextBox(_cboStatus);
            _cboStatus.SelectedIndexChanged += OnFilterChanged;

            _cboMethod = new ComboBox { Width = 160, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleTextBox(_cboMethod);
            _cboMethod.SelectedIndexChanged += OnFilterChanged;

            _lblDateHint = new Label { AutoSize = true, Margin = new Padding(0, 13, 0, 0) };
            UiStyle.StyleHintLabel(_lblDateHint);

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 4);
            filterRow.Controls.Add(_lblDateFrom);
            filterRow.Controls.Add(_dtpFrom);
            filterRow.Controls.Add(_lblDateTo);
            filterRow.Controls.Add(_dtpTo);
            filterRow.Controls.Add(_btnToday);
            filterRow.Controls.Add(_cboStatus);
            filterRow.Controls.Add(_cboMethod);
            filterRow.Controls.Add(_lblDateHint);

            _txtSearch = new TextBox { Width = 320, Margin = new Padding(0, 6, 8, 0) };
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
            _btnNew = new RoundedButton { Text = L.T("billing.createInvoice"), Width = 150 };
            UiStyle.StylePrimaryButton(_btnNew);
            _btnNew.Click += OnNewClick;

            _btnPay = new RoundedButton { Text = L.T("billing.payRemaining"), Width = 140 };
            UiStyle.StyleSecondaryButton(_btnPay);
            _btnPay.Click += OnPayClick;

            _btnCancel = new RoundedButton { Text = L.T("billing.cancelInvoice"), Width = 140 };
            UiStyle.StyleDangerButton(_btnCancel);
            _btnCancel.Click += OnCancelClick;

            _btnPrintA4 = new RoundedButton { Text = L.T("billing.printA4"), Width = 150 };
            UiStyle.StyleSecondaryButton(_btnPrintA4);
            _btnPrintA4.Click += async (_, _) => await PrintSelectedAsync(false);

            _btnPrintThermal = new RoundedButton { Text = L.T("billing.printThermal"), Width = 160 };
            UiStyle.StyleSecondaryButton(_btnPrintThermal);
            _btnPrintThermal.Click += async (_, _) => await PrintSelectedAsync(true);

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 8);
            actionRow.Controls.Add(_btnNew);
            actionRow.Controls.Add(_btnPay);
            actionRow.Controls.Add(_btnCancel);
            actionRow.Controls.Add(_btnPrintA4);
            actionRow.Controls.Add(_btnPrintThermal);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colInvoiceNo, "InvoiceID", 8);
            ConfigureColumn(_colInvoiceDate, "InvoiceDate", 12);
            ConfigureColumn(_colQueueDate, "QueueDate", 11);
            ConfigureColumn(_colQueueNo, "DailyQueueNumber", 7);
            ConfigureColumn(_colPatient, "PatientName", 19);
            ConfigureColumn(_colTotal, "TotalAmount", 8);
            ConfigureColumn(_colPaid, "AmountPaid", 8);
            ConfigureColumn(_colRemaining, "Remaining", 8);
            ConfigureColumn(_colStatus, "PaymentStatus", 8);
            ConfigureColumn(_colMethod, "PaymentMethod", 8);
            ConfigureColumn(_colCreatedBy, "CreatedByName", 9);

            UiStyle.CenterGridColumn(_colInvoiceNo);
            UiStyle.CenterGridColumn(_colInvoiceDate);
            UiStyle.CenterGridColumn(_colQueueDate);
            UiStyle.CenterGridColumn(_colQueueNo);
            UiStyle.CenterGridColumn(_colStatus);

            UiStyle.MoneyGridColumn(_colTotal);
            UiStyle.MoneyGridColumn(_colPaid);
            UiStyle.MoneyGridColumn(_colRemaining);

            _grid.Columns.AddRange(_colInvoiceNo, _colInvoiceDate, _colQueueDate, _colQueueNo,
                _colPatient, _colTotal, _colPaid, _colRemaining, _colStatus, _colMethod, _colCreatedBy);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            // ---------------- Fixed totals bar + footer ----------------
            _lblSummaryCount = CreateSummaryLabel(UiStyle.BoldFont, UiStyle.TextPrimary);
            _lblSummaryTotal = CreateSummaryLabel(UiStyle.BoldFont, UiStyle.Maroon);
            _lblSummaryPaid = CreateSummaryLabel(UiStyle.BoldFont, UiStyle.Success);
            _lblSummaryRemaining = CreateSummaryLabel(UiStyle.BoldFont, UiStyle.Danger);

            _lblLoadingMore = new Label
            {
                AutoSize = true,
                Visible = false,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(16, 10, 0, 0)
            };

            var footerRow = UiStyle.CreateToolbar();
            footerRow.Margin = new Padding(0, 8, 0, 0);
            footerRow.Controls.Add(_lblSummaryCount);
            footerRow.Controls.Add(_lblSummaryTotal);
            footerRow.Controls.Add(_lblSummaryPaid);
            footerRow.Controls.Add(_lblSummaryRemaining);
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
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(filterRow, 0, 2);
            root.Controls.Add(searchRow, 0, 3);
            root.Controls.Add(actionRow, 0, 4);
            root.Controls.Add(_grid, 0, 5);
            root.Controls.Add(footerRow, 0, 6);

            Controls.Add(root);

            // Shared infinite scroll (50-row chunks, no pager, fixed total count).
            _behavior = new GridBehavior<Invoice>(
                _grid,
                page => InvoiceBLL.GetPageAsync(
                    SelectedDateFrom(), SelectedDateTo(),
                    SelectedStatusFilter(), SelectedMethodFilter(),
                    _txtSearch.Text, page),
                invoice => invoice.InvoiceID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += OnFirstPageLoaded;
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type patient search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;

            UpdateSummary();
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "billing.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.BillingView))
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
        /// Reloads the first chunk and refreshes the fixed totals bar (the totals
        /// come from a separate aggregate over the whole filtered set).
        /// </summary>
        private async Task LoadDataAsync()
        {
            if (!HasClinic) return;
            await _behavior.ReloadAsync();
        }

        private async void OnFirstPageLoaded(object? sender, EventArgs e)
        {
            UpdateCountLabel();
            UpdateButtons();
            await RefreshTotalsAsync();
        }

        /// <summary>Loads the aggregate of the whole filtered set (all pages).</summary>
        private async Task RefreshTotalsAsync()
        {
            if (!HasClinic) return;

            int version = ++_totalsVersion;

            ServiceResult<InvoiceTotals> result = await InvoiceBLL.GetTotalsAsync(
                SelectedDateFrom(), SelectedDateTo(),
                SelectedStatusFilter(), SelectedMethodFilter(),
                _txtSearch.Text);

            // A newer filter change superseded this aggregate.
            if (version != _totalsVersion) return;
            if (IsDisposed || Disposing) return;

            if (result.Success && result.Data != null)
                _totals = result.Data;

            UpdateSummary();
        }

        private void UpdateCountLabel()
        {
            // The count is part of the fixed totals bar; the label is filled by
            // UpdateSummary with the SQL aggregate (all pages).
        }

        private void UpdateSummary()
        {
            _lblSummaryCount.Text = L.T("billing.summaryCount", _totals.InvoiceCount);
            _lblSummaryTotal.Text = L.T("billing.summaryTotal", Localization.FormatMoney(_totals.TotalAmount));
            _lblSummaryPaid.Text = L.T("billing.summaryPaid", Localization.FormatMoney(_totals.AmountPaid));
            _lblSummaryRemaining.Text = L.T("billing.summaryRemaining", Localization.FormatMoney(_totals.Remaining));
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

        private Invoice? SelectedInvoice()
        {
            return _behavior.SelectedItem;
        }

        // ------------------------------------------------------------------
        //  Filters
        // ------------------------------------------------------------------
        private DateTime? SelectedDateFrom() => _dtpFrom.Checked ? _dtpFrom.Value.Date : (DateTime?)null;

        private DateTime? SelectedDateTo() => _dtpTo.Checked ? _dtpTo.Value.Date : (DateTime?)null;

        private string? SelectedStatusFilter()
        {
            return _cboStatus.SelectedItem is StatusFilter filter ? filter.Value : null;
        }

        private string? SelectedMethodFilter()
        {
            return _cboMethod.SelectedItem is MethodFilter filter ? filter.Value : null;
        }

        private void BuildStatusFilterItems()
        {
            string? selected = SelectedStatusFilter();

            _updatingFilters = true;
            try
            {
                _cboStatus.Items.Clear();
                _cboStatus.Items.Add(new StatusFilter
                {
                    Value = null,
                    Display = L.T("billing.filterAllStatuses")
                });

                foreach (string status in InvoiceStatuses.All)
                {
                    _cboStatus.Items.Add(new StatusFilter
                    {
                        Value = status,
                        Display = L.T(InvoiceStatuses.ToDisplayKey(status))
                    });
                }

                int index = 0;
                if (!string.IsNullOrEmpty(selected))
                {
                    for (int i = 0; i < _cboStatus.Items.Count; i++)
                    {
                        if (_cboStatus.Items[i] is StatusFilter filter &&
                            string.Equals(filter.Value, selected, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                }

                if (_cboStatus.Items.Count > 0)
                    _cboStatus.SelectedIndex = index;
            }
            finally
            {
                _updatingFilters = false;
            }
        }

        private void BuildMethodFilterItems()
        {
            string? selected = SelectedMethodFilter();

            _updatingFilters = true;
            try
            {
                _cboMethod.Items.Clear();
                _cboMethod.Items.Add(new MethodFilter
                {
                    Value = null,
                    Display = L.T("billing.filterAllMethods")
                });

                foreach (string method in PaymentMethods.All)
                {
                    _cboMethod.Items.Add(new MethodFilter
                    {
                        Value = method,
                        Display = L.T(PaymentMethods.ToDisplayKey(method))
                    });
                }

                int index = 0;
                if (!string.IsNullOrEmpty(selected))
                {
                    for (int i = 0; i < _cboMethod.Items.Count; i++)
                    {
                        if (_cboMethod.Items[i] is MethodFilter filter &&
                            string.Equals(filter.Value, selected, StringComparison.OrdinalIgnoreCase))
                        {
                            index = i;
                            break;
                        }
                    }
                }

                if (_cboMethod.Items.Count > 0)
                    _cboMethod.SelectedIndex = index;
            }
            finally
            {
                _updatingFilters = false;
            }
        }

        private async void OnFilterChanged(object? sender, EventArgs e)
        {
            if (_updatingFilters) return;
            await ApplySearchAsync();
        }

        private async void OnTodayClick(object? sender, EventArgs e)
        {
            _updatingFilters = true;
            try
            {
                _dtpFrom.Value = DateTime.Today;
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

        // ------------------------------------------------------------------
        //  Buttons
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool hasClinic = HasClinic;
            bool canCreate = hasClinic && Can(Permission.BillingCreate);
            bool canCollect = hasClinic && Can(Permission.BillingCollectPayment);
            bool canCancel = hasClinic && Can(Permission.BillingCancel);

            Invoice? invoice = SelectedInvoice();
            bool hasInvoice = invoice != null;
            bool payable = hasInvoice && InvoiceBLL.CanCollect(invoice!.PaymentStatus) && invoice.Remaining > 0;

            _btnNew.Enabled = canCreate;

            _btnPay.Enabled = canCollect && payable;
            _btnPay.Visible = canCollect;

            _btnCancel.Enabled = canCancel && hasInvoice &&
                                 InvoiceBLL.CanCancel(invoice!.PaymentStatus) &&
                                 InvoiceBLL.IsCancellationDateAllowed(invoice.InvoiceDate);
            _btnCancel.Visible = canCancel;

            _btnPrintA4.Enabled = hasClinic && hasInvoice;
            _btnPrintThermal.Enabled = hasClinic && hasInvoice;

            _btnRefresh.Enabled = hasClinic;
            _txtSearch.Enabled = hasClinic;
            _dtpFrom.Enabled = hasClinic;
            _dtpTo.Enabled = hasClinic;
            _btnToday.Enabled = hasClinic;
            _cboStatus.Enabled = hasClinic;
            _cboMethod.Enabled = hasClinic;
        }

        private async void OnNewClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.BillingCreate))
            {
                DenyAccess();
                return;
            }

            if (!HasClinic)
            {
                ShowWarning(L.T("billing.noClinic"));
                return;
            }

            using var form = new InvoiceForm();
            if (form.ShowDialog(this) != DialogResult.OK || form.SavedInvoice == null) return;

            // Make sure the new invoice is visible whatever the current filters are.
            _updatingFilters = true;
            try
            {
                _dtpFrom.Value = form.SavedInvoice.QueueDate.Date;
                _dtpFrom.Checked = true;
                _dtpTo.Value = form.SavedInvoice.QueueDate.Date;
                _dtpTo.Checked = true;
            }
            finally
            {
                _updatingFilters = false;
            }

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("billing.saved", form.SavedInvoice.DailyQueueNumber));

            if (Confirm(L.T("billing.printNow")))
                await PreviewInvoiceAsync(form.SavedInvoice, false);
        }

        private async void OnPayClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.BillingCollectPayment))
            {
                DenyAccess();
                return;
            }

            Invoice? invoice = SelectedInvoice();
            if (invoice == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!InvoiceBLL.CanCollect(invoice.PaymentStatus))
            {
                ShowWarning(L.T(invoice.IsCancelled ? "billing.cannotPayCancelled" : "billing.alreadyPaid"));
                return;
            }

            if (invoice.Remaining <= 0)
            {
                ShowWarning(L.T("billing.alreadyPaid"));
                return;
            }

            using var form = new PaymentForm(invoice);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("billing.paymentSaved"));
        }

        private async void OnCancelClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.BillingCancel))
            {
                DenyAccess();
                return;
            }

            Invoice? invoice = SelectedInvoice();
            if (invoice == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!InvoiceBLL.CanCancel(invoice.PaymentStatus))
            {
                ShowWarning(L.T("billing.alreadyCancelled"));
                return;
            }

            if (!InvoiceBLL.IsCancellationDateAllowed(invoice.InvoiceDate))
            {
                ShowWarning(L.T("billing.cancelTodayOnly"));
                return;
            }

            using var form = new CancelInvoiceForm(invoice);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("billing.cancelled"));
        }

        private async Task PrintSelectedAsync(bool thermal)
        {
            Invoice? invoice = SelectedInvoice();
            if (invoice == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            await PreviewInvoiceAsync(invoice, thermal);
        }

        /// <summary>Loads the clinic header and shows the invoice preview (A4 or 80 mm).</summary>
        private async Task PreviewInvoiceAsync(Invoice invoice, bool thermal)
        {
            await RunSafeAsync(async () =>
            {
                ServiceResult preview = await InvoiceWorkflow.ShowPreviewAsync(invoice, thermal, this);
                if (!preview.Success)
                    ShowWarning(preview.Message);
            });
        }

        private async void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;

            Invoice? invoice = SelectedInvoice();
            if (invoice == null) return;

            // Double-click pays an open balance, otherwise previews the A4 invoice.
            if (Can(Permission.BillingCollectPayment) &&
                InvoiceBLL.CanCollect(invoice.PaymentStatus) &&
                invoice.Remaining > 0)
            {
                OnPayClick(sender, EventArgs.Empty);
                return;
            }

            await PreviewInvoiceAsync(invoice, false);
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

        private static Label CreateSummaryLabel(Font font, Color foreColor)
        {
            return new Label
            {
                AutoSize = true,
                Font = font,
                ForeColor = foreColor,
                Margin = new Padding(0, 10, 18, 0)
            };
        }

        private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;

            if (_grid.Rows[e.RowIndex].DataBoundItem is not Invoice invoice) return;

            if (e.ColumnIndex == _colInvoiceNo.Index)
            {
                e.Value = invoice.InvoiceID.ToString(Localization.FormatCulture);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colInvoiceDate.Index)
            {
                e.Value = Localization.FormatDateTime(invoice.InvoiceDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colQueueDate.Index)
            {
                e.Value = Localization.FormatDate(invoice.QueueDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colQueueNo.Index)
            {
                e.Value = invoice.DailyQueueNumber.ToString(Localization.FormatCulture);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colTotal.Index)
            {
                e.Value = Localization.FormatMoney(invoice.TotalAmount);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colPaid.Index)
            {
                e.Value = Localization.FormatMoney(invoice.AmountPaid);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colRemaining.Index)
            {
                e.Value = Localization.FormatMoney(invoice.Remaining);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colStatus.Index)
            {
                e.Value = L.T(invoice.PaymentStatusDisplayKey);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colMethod.Index)
            {
                e.Value = L.T(invoice.PaymentMethodDisplayKey);
                e.FormattingApplied = true;
            }

            if (e.CellStyle == null) return;

            Color background = InvoiceVisuals.RowBackColor(invoice.PaymentStatus);
            if (background != Color.Empty)
                e.CellStyle.BackColor = background;

            e.CellStyle.ForeColor = InvoiceVisuals.RowForeColor(invoice.PaymentStatus);

            if (e.ColumnIndex == _colStatus.Index)
            {
                e.CellStyle.Font = UiStyle.BoldFont;
                e.CellStyle.ForeColor = invoice.PaymentStatus switch
                {
                    InvoiceStatuses.Paid => UiStyle.Success,
                    InvoiceStatuses.Partial => UiStyle.Warning,
                    InvoiceStatuses.Unpaid => UiStyle.Danger,
                    _ => UiStyle.TextMuted
                };
            }
            else if (e.ColumnIndex == _colRemaining.Index && invoice.Remaining > 0 && !invoice.IsCancelled)
            {
                e.CellStyle.ForeColor = UiStyle.Danger;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("billing.title");
            _lblNoClinic.Text = L.T("billing.noClinic");

            _lblDateFrom.Text = L.T("billing.dateFrom");
            _lblDateTo.Text = L.T("billing.dateTo");
            _lblDateHint.Text = L.T("billing.dateFilterHint");
            _btnToday.Text = L.T("common.today");

            _txtSearch.PlaceholderText = L.T("billing.searchPlaceholder");
            _btnRefresh.Text = L.T("common.refresh");

            _btnNew.Text = L.T("billing.createInvoice");
            _btnPay.Text = L.T("billing.payRemaining");
            _btnCancel.Text = L.T("billing.cancelInvoice");
            _btnPrintA4.Text = L.T("billing.printA4");
            _btnPrintThermal.Text = L.T("billing.printThermal");

            _colInvoiceNo.HeaderText = L.T("billing.invoiceNumber");
            _colInvoiceDate.HeaderText = L.T("billing.invoiceDate");
            _colQueueDate.HeaderText = L.T("billing.queueDate");
            _colQueueNo.HeaderText = L.T("billing.queueNumber");
            _colPatient.HeaderText = L.T("billing.patientName");
            _colTotal.HeaderText = L.T("billing.total");
            _colPaid.HeaderText = L.T("billing.paidAmount");
            _colRemaining.HeaderText = L.T("billing.remaining");
            _colStatus.HeaderText = L.T("billing.paymentStatus");
            _colMethod.HeaderText = L.T("billing.paymentMethod");
            _colCreatedBy.HeaderText = L.T("common.createdBy");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            _lblNoClinic.TextAlign = alignment;

            BuildStatusFilterItems();
            BuildMethodFilterItems();

            UiStyle.AlignNumberColumn(_colTotal);
            UiStyle.AlignNumberColumn(_colPaid);
            UiStyle.AlignNumberColumn(_colRemaining);

            _lblNoClinic.Visible = !HasClinic;

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateSummary();
            UpdateButtons();
            _grid.Refresh();
        }

        // ------------------------------------------------------------------
        //  Control factories
        // ------------------------------------------------------------------
        private static DateTimePicker CreateDatePicker()
        {
            var picker = new DateTimePicker
            {
                Width = 150,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = Localization.DatePattern,
                ShowCheckBox = true,
                Checked = true,
                Value = DateTime.Today,
                Margin = new Padding(0, 4, 0, 0)
            };

            UiStyle.StyleTextBox(picker);
            return picker;
        }
    }
}
