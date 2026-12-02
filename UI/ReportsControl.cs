using System;
using System.Collections.Generic;
using System.Drawing;
using System.Globalization;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Financial Reports module (Doctor / SuperAdmin only).
    ///
    ///  - period (two date pickers) + optional payment status filter, then
    ///    "Generate" builds the report through <see cref="ReportBLL"/>,
    ///  - KPI cards: revenue actually collected, expenses, net income,
    ///    outstanding balance and invoice count,
    ///  - a GDI+ bar chart of the revenue per day (<see cref="ReportBarChart"/>),
    ///  - four grids: by day, by payment method, by doctor and the cancelled
    ///    invoices (date, invoice number, patient, amount, reason, cancelled by),
    ///  - "Export Excel" (ClosedXML, <see cref="ReportExcelExporter"/>) and
    ///    "Print" (A4 preview, <see cref="ReportPrinter"/>).
    ///
    /// This screen never touches SQL; every number comes from the BLL.
    /// </summary>
    public sealed class ReportsControl : BaseUserControl
    {
        /// <summary>Entry of the payment status filter ("All statuses" has Value = null).</summary>
        private sealed class StatusFilter
        {
            public string? Value { get; init; }
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblDateFrom;
        private readonly Label _lblDateTo;
        private readonly Label _lblStatus;
        private readonly DateTimePicker _dtpFrom;
        private readonly DateTimePicker _dtpTo;
        private readonly ComboBox _cboStatus;
        private readonly Button _btnGenerate;
        private readonly Button _btnThisMonth;
        private readonly Button _btnThisYear;
        private readonly Button _btnExport;
        private readonly Button _btnPrint;
        private readonly Label _lblPeriod;
        private readonly Label _lblHint;

        private readonly KpiCard _cardRevenue;
        private readonly KpiCard _cardExpenses;
        private readonly KpiCard _cardNet;
        private readonly KpiCard _cardOutstanding;
        private readonly KpiCard _cardInvoices;

        private readonly ReportBarChart _chart;

        private readonly TabControl _tabs;
        private readonly TabPage _tabDay;
        private readonly TabPage _tabMethod;
        private readonly TabPage _tabDoctor;
        private readonly TabPage _tabCancelled;

        private readonly DataGridView _gridDay;
        private readonly DataGridView _gridMethod;
        private readonly DataGridView _gridDoctor;
        private readonly DataGridView _gridCancelled;

        private readonly DataGridViewTextBoxColumn _dayColDay = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _dayColCount = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _dayColCollected = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _dayColExpenses = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _dayColNet = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _methodColName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _methodColCount = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _methodColCollected = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _doctorColName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _doctorColCount = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _doctorColCollected = new DataGridViewTextBoxColumn();

        private readonly DataGridViewTextBoxColumn _cancelColDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _cancelColInvoice = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _cancelColPatient = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _cancelColAmount = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _cancelColReason = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _cancelColBy = new DataGridViewTextBoxColumn();

        private FinancialReport? _report;
        private Clinic? _clinic;
        private bool _updatingFilters;
        private bool _loading;

        public ReportsControl()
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

            _lblStatus = new Label { AutoSize = true, Margin = new Padding(10, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblStatus);

            _cboStatus = new ComboBox { Width = 170, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleTextBox(_cboStatus);

            _btnGenerate = new RoundedButton { Text = L.T("reports.generate"), Width = 130, Margin = new Padding(0, 4, 6, 0) };
            UiStyle.StylePrimaryButton(_btnGenerate);
            _btnGenerate.Click += async (_, _) => await LoadReportAsync();

            _btnThisMonth = new RoundedButton { Text = L.T("reports.thisMonth"), Width = 120, Margin = new Padding(0, 4, 6, 0) };
            UiStyle.StyleSecondaryButton(_btnThisMonth);
            _btnThisMonth.Click += OnThisMonthClick;

            _btnThisYear = new RoundedButton { Text = L.T("reports.thisYear"), Width = 120, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnThisYear);
            _btnThisYear.Click += OnThisYearClick;

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 4);
            filterRow.Controls.Add(_lblDateFrom);
            filterRow.Controls.Add(_dtpFrom);
            filterRow.Controls.Add(_lblDateTo);
            filterRow.Controls.Add(_dtpTo);
            filterRow.Controls.Add(_lblStatus);
            filterRow.Controls.Add(_cboStatus);
            filterRow.Controls.Add(_btnGenerate);
            filterRow.Controls.Add(_btnThisMonth);
            filterRow.Controls.Add(_btnThisYear);

            // ---------------- Actions ----------------
            _btnExport = new RoundedButton { Text = L.T("reports.exportExcel"), Width = 160 };
            UiStyle.StyleSecondaryButton(_btnExport);
            _btnExport.Click += async (_, _) => await ExportExcelAsync();

            _btnPrint = new RoundedButton { Text = L.T("reports.print"), Width = 150 };
            UiStyle.StyleSecondaryButton(_btnPrint);
            _btnPrint.Click += async (_, _) => await PrintReportAsync();

            _lblPeriod = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 10, 16, 0)
            };

            _lblHint = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(0, 12, 0, 0)
            };

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 6);
            actionRow.Controls.Add(_btnExport);
            actionRow.Controls.Add(_btnPrint);
            actionRow.Controls.Add(_lblPeriod);
            actionRow.Controls.Add(_lblHint);

            // ---------------- KPI cards ----------------
            _cardRevenue = new KpiCard();
            _cardExpenses = new KpiCard();
            _cardNet = new KpiCard();
            _cardOutstanding = new KpiCard();
            _cardInvoices = new KpiCard();

            var cards = new FlowLayoutPanel
            {
                Dock = DockStyle.Top,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                AutoScroll = false,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 8)
            };
            cards.Controls.Add(_cardRevenue);
            cards.Controls.Add(_cardExpenses);
            cards.Controls.Add(_cardNet);
            cards.Controls.Add(_cardOutstanding);
            cards.Controls.Add(_cardInvoices);

            // ---------------- Chart ----------------
            _chart = new ReportBarChart { Dock = DockStyle.Fill, Margin = new Padding(0, 0, 0, 8) };

            // ---------------- Tabs + grids ----------------
            _gridDay = CreateGrid();
            _gridMethod = CreateGrid();
            _gridDoctor = CreateGrid();
            _gridCancelled = CreateGrid();

            ConfigureColumn(_dayColDay, "Day", 22);
            ConfigureColumn(_dayColCount, "InvoiceCount", 14);
            ConfigureColumn(_dayColCollected, "Collected", 22);
            ConfigureColumn(_dayColExpenses, "Expenses", 21);
            ConfigureColumn(_dayColNet, "Net", 21);
            UiStyle.CenterGridColumn(_dayColDay);
            UiStyle.CenterGridColumn(_dayColCount);
            UiStyle.MoneyGridColumn(_dayColCollected);
            UiStyle.MoneyGridColumn(_dayColExpenses);
            UiStyle.MoneyGridColumn(_dayColNet);
            _gridDay.Columns.AddRange(_dayColDay, _dayColCount, _dayColCollected, _dayColExpenses, _dayColNet);

            ConfigureColumn(_methodColName, "Method", 50);
            ConfigureColumn(_methodColCount, "InvoiceCount", 20);
            ConfigureColumn(_methodColCollected, "Collected", 30);
            UiStyle.CenterGridColumn(_methodColCount);
            UiStyle.MoneyGridColumn(_methodColCollected);
            _gridMethod.Columns.AddRange(_methodColName, _methodColCount, _methodColCollected);

            ConfigureColumn(_doctorColName, "Doctor", 50);
            ConfigureColumn(_doctorColCount, "InvoiceCount", 20);
            ConfigureColumn(_doctorColCollected, "Collected", 30);
            UiStyle.CenterGridColumn(_doctorColCount);
            UiStyle.MoneyGridColumn(_doctorColCollected);
            _gridDoctor.Columns.AddRange(_doctorColName, _doctorColCount, _doctorColCollected);

            ConfigureColumn(_cancelColDate, "CancelledDate", 18);
            ConfigureColumn(_cancelColInvoice, "InvoiceNumber", 12);
            ConfigureColumn(_cancelColPatient, "PatientName", 22);
            ConfigureColumn(_cancelColAmount, "Amount", 15);
            ConfigureColumn(_cancelColReason, "Reason", 23);
            ConfigureColumn(_cancelColBy, "CancelledBy", 18);
            UiStyle.CenterGridColumn(_cancelColDate);
            UiStyle.CenterGridColumn(_cancelColInvoice);
            UiStyle.MoneyGridColumn(_cancelColAmount);
            _gridCancelled.Columns.AddRange(_cancelColDate, _cancelColInvoice, _cancelColPatient,
                _cancelColAmount, _cancelColReason, _cancelColBy);

            _tabDay = CreateTabPage(_gridDay);
            _tabMethod = CreateTabPage(_gridMethod);
            _tabDoctor = CreateTabPage(_gridDoctor);
            _tabCancelled = CreateTabPage(_gridCancelled);

            _tabs = new TabControl
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0),
                Font = UiStyle.DefaultFont
            };
            _tabs.TabPages.Add(_tabDay);
            _tabs.TabPages.Add(_tabMethod);
            _tabs.TabPages.Add(_tabDoctor);
            _tabs.TabPages.Add(_tabCancelled);

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // no clinic
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // filters
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // actions
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));       // cards
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 220F)); // chart
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));  // tabs

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(filterRow, 0, 2);
            root.Controls.Add(actionRow, 0, 3);
            root.Controls.Add(cards, 0, 4);
            root.Controls.Add(_chart, 0, 5);
            root.Controls.Add(_tabs, 0, 6);

            Controls.Add(root);
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "reports.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.ReportsView))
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

            await RunSafeAsync(LoadReportAsync);
        }

        // ------------------------------------------------------------------
        //  Report
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadReportAsync()
        {
            if (!HasClinic || _loading) return;

            if (!Can(Permission.ReportsView))
            {
                DenyAccess();
                return;
            }

            _loading = true;
            UpdateButtons();

            try
            {
                ServiceResult<FinancialReport> result = await ReportBLL.GetAsync(
                    _dtpFrom.Checked ? _dtpFrom.Value.Date : (DateTime?)null,
                    _dtpTo.Checked ? _dtpTo.Value.Date : (DateTime?)null,
                    SelectedStatusFilter());

                if (IsDisposed || Disposing) return;

                if (!result.Success || result.Data == null)
                {
                    ShowWarning(result.Message);
                    return;
                }

                _report = result.Data;
                RenderReport();
            }
            finally
            {
                _loading = false;
                UpdateButtons();
            }
        }

        /// <summary>Paints every widget from the current report (also used on a language switch).</summary>
        private void RenderReport()
        {
            FinancialReport? report = _report;

            if (report == null)
            {
                _cardRevenue.Value = "0.00";
                _cardExpenses.Value = "0.00";
                _cardNet.Value = "0.00";
                _cardOutstanding.Value = "0.00";
                _cardInvoices.Value = "0";

                _lblPeriod.Text = L.T("reports.period",
                    Localization.FormatDate(_dtpFrom.Value.Date),
                    Localization.FormatDate(_dtpTo.Value.Date));

                _chart.SetData(Array.Empty<ReportChartItem>(), L.T("reports.chartTitle"), L.T("reports.noData"));
                _gridDay.Rows.Clear();
                _gridMethod.Rows.Clear();
                _gridDoctor.Rows.Clear();
                _gridCancelled.Rows.Clear();
                return;
            }

            _cardRevenue.Value = Localization.FormatMoney(report.TotalRevenue);
            _cardExpenses.Value = Localization.FormatMoney(report.TotalExpenses);
            _cardNet.Value = Localization.FormatMoney(report.NetIncome);
            _cardNet.ValueColor = report.NetIncome < 0m ? UiStyle.Danger : UiStyle.Maroon;
            _cardOutstanding.Value = Localization.FormatMoney(report.Outstanding);
            _cardInvoices.Value = report.InvoiceCount.ToString(Localization.FormatCulture);

            _lblPeriod.Text = L.T("reports.period",
                Localization.FormatDate(report.DateFrom),
                Localization.FormatDate(report.DateTo));

            // ---------------- Chart (revenue by day) ----------------
            var chartItems = new List<ReportChartItem>(report.ByDay.Count);
            foreach (ReportDayRow day in report.ByDay)
            {
                chartItems.Add(new ReportChartItem
                {
                    Label = day.Day.ToString("dd/MM", CultureInfo.InvariantCulture),
                    Value = day.Collected
                });
            }

            _chart.SetData(chartItems, L.T("reports.chartTitle"), L.T("reports.chartEmpty"));

            // ---------------- Grids ----------------
            _gridDay.Rows.Clear();
            foreach (ReportDayRow day in report.ByDay)
            {
                int index = _gridDay.Rows.Add(
                    Localization.FormatDate(day.Day),
                    day.InvoiceCount.ToString(Localization.FormatCulture),
                    Localization.FormatMoney(day.Collected),
                    Localization.FormatMoney(day.Expenses),
                    Localization.FormatMoney(day.Net));

                if (day.Net < 0m)
                    _gridDay.Rows[index].Cells[_dayColNet.Index].Style.ForeColor = UiStyle.Danger;
            }

            _gridMethod.Rows.Clear();
            foreach (ReportMethodRow method in report.ByMethod)
            {
                _gridMethod.Rows.Add(
                    L.T(PaymentMethods.ToDisplayKey(method.PaymentMethod)),
                    method.InvoiceCount.ToString(Localization.FormatCulture),
                    Localization.FormatMoney(method.Collected));
            }

            _gridDoctor.Rows.Clear();
            foreach (ReportDoctorRow doctor in report.ByDoctor)
            {
                _gridDoctor.Rows.Add(
                    string.IsNullOrWhiteSpace(doctor.DoctorName)
                        ? L.T("reports.noDoctor")
                        : doctor.DoctorName,
                    doctor.InvoiceCount.ToString(Localization.FormatCulture),
                    Localization.FormatMoney(doctor.Collected));
            }

            // ---------------- Cancelled invoices (kept, never deleted) ----------------
            _gridCancelled.Rows.Clear();
            foreach (ReportCancelledInvoiceRow cancelled in report.CancelledInvoices)
            {
                string date = cancelled.CancelledDate.HasValue
                    ? Localization.FormatDateTime(cancelled.CancelledDate.Value)
                    : Localization.FormatDate(cancelled.QueueDate);

                int index = _gridCancelled.Rows.Add(
                    date,
                    cancelled.InvoiceID.ToString(Localization.FormatCulture),
                    cancelled.PatientName,
                    Localization.FormatMoney(cancelled.TotalAmount),
                    cancelled.CancelReason,
                    string.IsNullOrWhiteSpace(cancelled.CancelledByName)
                        ? L.T("common.none")
                        : cancelled.CancelledByName);

                _gridCancelled.Rows[index].Cells[_cancelColDate.Index].ToolTipText =
                    L.T("billing.invoiceDate") + ": " + Localization.FormatDate(cancelled.QueueDate);
                _gridCancelled.Rows[index].Cells[_cancelColReason.Index].ToolTipText =
                    cancelled.CancelReason;
            }
        }

        // ------------------------------------------------------------------
        //  Export / print
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task ExportExcelAsync()
        {
            if (!Can(Permission.ReportsExport))
            {
                DenyAccess();
                return;
            }

            if (_report == null)
            {
                await RunSafeAsync(LoadReportAsync);
                if (_report == null) return;
            }

            using var dialog = new SaveFileDialog
            {
                Filter = L.T("reports.exportDialogFilter"),
                FileName = ReportExcelExporter.SuggestedFileName(_report!),
                DefaultExt = "xlsx",
                AddExtension = true,
                OverwritePrompt = true,
                Title = L.T("reports.exportExcel")
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                SetBusy(true);
                ReportExcelExporter.Export(_report!, _clinic, dialog.FileName);
                await ReportBLL.LogExportAsync(_report, dialog.FileName);
                ShowSuccess(L.T("reports.exportedTo", dialog.FileName));
            }
            catch (Exception ex)
            {
                ShowError(L.T("reports.exportFailed"), ex);
            }
            finally
            {
                SetBusy(false);
            }
        }

        private async System.Threading.Tasks.Task PrintReportAsync()
        {
            if (!Can(Permission.PrintDocuments))
            {
                DenyAccess();
                return;
            }

            if (_report == null)
            {
                await RunSafeAsync(LoadReportAsync);
                if (_report == null) return;
            }

            try
            {
                SetBusy(true);

                if (_clinic == null)
                {
                    ServiceResult<Clinic> clinicResult = await ReportBLL.GetClinicAsync();
                    if (!clinicResult.Success || clinicResult.Data == null)
                    {
                        ShowWarning(clinicResult.Message);
                        return;
                    }

                    _clinic = clinicResult.Data;
                }

                ReportPrinter.Preview(_report!, _clinic, this);
            }
            catch (Exception ex)
            {
                ShowError(L.T("reports.printFailed"), ex);
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ------------------------------------------------------------------
        //  Filters
        // ------------------------------------------------------------------
        private string? SelectedStatusFilter()
        {
            return _cboStatus.SelectedItem is StatusFilter filter ? filter.Value : null;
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
                    Display = L.T("reports.filterAllStatuses")
                });

                foreach (string status in InvoiceStatuses.All)
                {
                    if (string.Equals(status, InvoiceStatuses.Cancelled, StringComparison.OrdinalIgnoreCase))
                        continue;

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

        private void OnFilterChanged(object? sender, EventArgs e)
        {
            if (_updatingFilters) return;

            // Filters do not query automatically: the user presses Generate (or a preset).
            UpdateButtons();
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

            await LoadReportAsync();
        }

        private async void OnThisYearClick(object? sender, EventArgs e)
        {
            _updatingFilters = true;
            try
            {
                _dtpFrom.Value = new DateTime(DateTime.Today.Year, 1, 1);
                _dtpFrom.Checked = true;
                _dtpTo.Value = DateTime.Today;
                _dtpTo.Checked = true;
            }
            finally
            {
                _updatingFilters = false;
            }

            await LoadReportAsync();
        }

        // ------------------------------------------------------------------
        //  Buttons state
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool ready = HasClinic && !_loading;

            _btnGenerate.Enabled = ready;
            _btnThisMonth.Enabled = ready;
            _btnThisYear.Enabled = ready;
            _dtpFrom.Enabled = ready;
            _dtpTo.Enabled = ready;
            _cboStatus.Enabled = ready;

            bool hasData = _report != null;

            _btnExport.Visible = Can(Permission.ReportsExport);
            _btnExport.Enabled = ready && hasData;

            _btnPrint.Visible = Can(Permission.PrintDocuments);
            _btnPrint.Enabled = ready && hasData;
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("reports.title");
            _lblNoClinic.Text = L.T("reports.noClinic");

            _lblDateFrom.Text = L.T("reports.dateFrom");
            _lblDateTo.Text = L.T("reports.dateTo");
            _lblStatus.Text = L.T("reports.filterStatus");

            _btnGenerate.Text = L.T("reports.generate");
            _btnThisMonth.Text = L.T("reports.thisMonth");
            _btnThisYear.Text = L.T("reports.thisYear");
            _btnExport.Text = L.T("reports.exportExcel");
            _btnPrint.Text = L.T("reports.print");

            _lblHint.Text = L.T("reports.filterHint");

            _cardRevenue.Caption = L.T("reports.totalRevenue");
            _cardExpenses.Caption = L.T("reports.totalExpenses");
            _cardNet.Caption = L.T("reports.netIncome");
            _cardOutstanding.Caption = L.T("reports.outstanding");
            _cardInvoices.Caption = L.T("reports.invoiceCount");

            _cardRevenue.ApplyDirection();
            _cardExpenses.ApplyDirection();
            _cardNet.ApplyDirection();
            _cardOutstanding.ApplyDirection();
            _cardInvoices.ApplyDirection();

            _tabDay.Text = L.T("reports.byDay");
            _tabMethod.Text = L.T("reports.byMethod");
            _tabDoctor.Text = L.T("reports.byDoctor");
            _tabCancelled.Text = L.T("reports.cancelledInvoices");

            _dayColDay.HeaderText = L.T("reports.day");
            _dayColCount.HeaderText = L.T("reports.invoiceCount");
            _dayColCollected.HeaderText = L.T("reports.collected");
            _dayColExpenses.HeaderText = L.T("reports.expenses");
            _dayColNet.HeaderText = L.T("reports.net");

            _methodColName.HeaderText = L.T("reports.method");
            _methodColCount.HeaderText = L.T("reports.invoiceCount");
            _methodColCollected.HeaderText = L.T("reports.collected");

            _doctorColName.HeaderText = L.T("reports.doctor");
            _doctorColCount.HeaderText = L.T("reports.invoiceCount");
            _doctorColCollected.HeaderText = L.T("reports.collected");

            _cancelColDate.HeaderText = L.T("reports.cancelledAt");
            _cancelColInvoice.HeaderText = L.T("billing.invoiceNumber");
            _cancelColPatient.HeaderText = L.T("billing.patientName");
            _cancelColAmount.HeaderText = L.T("reports.amount");
            _cancelColReason.HeaderText = L.T("reports.cancelledReason");
            _cancelColBy.HeaderText = L.T("reports.cancelledBy");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            _lblNoClinic.TextAlign = alignment;
            _lblPeriod.TextAlign = alignment;
            _lblHint.TextAlign = alignment;

            UiStyle.AlignNumberColumn(_dayColCollected);
            UiStyle.AlignNumberColumn(_dayColExpenses);
            UiStyle.AlignNumberColumn(_dayColNet);
            UiStyle.AlignNumberColumn(_methodColCollected);
            UiStyle.AlignNumberColumn(_doctorColCollected);
            UiStyle.AlignNumberColumn(_cancelColAmount);

            _lblNoClinic.Visible = !HasClinic;

            BuildStatusFilterItems();
            RenderReport();
            UpdateButtons();
        }

        // ------------------------------------------------------------------
        //  Factories
        // ------------------------------------------------------------------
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

        private static TabPage CreateTabPage(Control content)
        {
            var page = new TabPage
            {
                BackColor = UiStyle.White,
                Padding = new Padding(4)
            };
            page.Controls.Add(content);
            return page;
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

        private static DateTime FirstDayOfMonth()
        {
            DateTime today = DateTime.Today;
            return new DateTime(today.Year, today.Month, 1);
        }
    }
}
