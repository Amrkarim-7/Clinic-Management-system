using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Dashboard: the first screen of the shell.
    ///
    ///  - operational KPI cards for every role (today's patients, pending
    ///    appointments, today's invoices),
    ///  - financial cards only for roles with Permission.DashboardFinancials
    ///    (today's revenue, outstanding balance, this month's net income),
    ///  - the values come from dbo.usp_Dashboard through <see cref="DashboardBLL"/>,
    ///  - a "Refresh now" button and an automatic refresh every 60 seconds
    ///    (silent: no message box for a background failure),
    ///  - a SuperAdmin (no clinic) gets a localized hint instead of numbers.
    ///
    /// This screen never touches SQL; every number comes from the BLL.
    /// </summary>
    public sealed class DashboardControl : BaseUserControl
    {
        /// <summary>Automatic refresh interval (60 seconds).</summary>
        public const int AutoRefreshIntervalMs = 60000;

        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblLastUpdated;
        private readonly CheckBox _chkAutoRefresh;
        private readonly Button _btnRefresh;
        private readonly Label _lblFinancialHidden;

        private readonly KpiCard _cardTodayPatients;
        private readonly KpiCard _cardPendingAppointments;
        private readonly KpiCard _cardTodayInvoices;
        private readonly KpiCard _cardTodayRevenue;
        private readonly KpiCard _cardOutstanding;
        private readonly KpiCard _cardMonthNet;

        private readonly FlowLayoutPanel _cards;
        private readonly System.Windows.Forms.Timer _timer;

        private DashboardSnapshot? _snapshot;
        private bool _loading;

        public DashboardControl()
        {
            _lblTitle = new Label { AutoSize = true, Margin = new Padding(0, 0, 0, 8) };
            UiStyle.StyleTitleLabel(_lblTitle);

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

            // ---------------- Toolbar ----------------
            _btnRefresh = new RoundedButton { Text = L.T("dashboard.refreshNow"), Width = 150, Margin = new Padding(0, 4, 12, 0) };
            UiStyle.StylePrimaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(() => RefreshAsync(silent: false));

            _chkAutoRefresh = new CheckBox
            {
                Text = L.T("dashboard.autoRefresh"),
                Checked = true,
                AutoSize = true,
                Margin = new Padding(0, 12, 12, 0)
            };
            UiStyle.StyleTextBox(_chkAutoRefresh);
            _chkAutoRefresh.CheckedChanged += OnAutoRefreshChanged;

            _lblLastUpdated = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(0, 12, 0, 0)
            };

            var toolbar = UiStyle.CreateToolbar();
            toolbar.Margin = new Padding(0, 0, 0, 10);
            toolbar.Controls.Add(_btnRefresh);
            toolbar.Controls.Add(_chkAutoRefresh);
            toolbar.Controls.Add(_lblLastUpdated);

            // ---------------- KPI cards ----------------
            _cardTodayPatients = new KpiCard();
            _cardPendingAppointments = new KpiCard();
            _cardTodayInvoices = new KpiCard();
            _cardTodayRevenue = new KpiCard();
            _cardOutstanding = new KpiCard();
            _cardMonthNet = new KpiCard();

            _cards = new FlowLayoutPanel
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
            _cards.Controls.Add(_cardTodayPatients);
            _cards.Controls.Add(_cardPendingAppointments);
            _cards.Controls.Add(_cardTodayInvoices);
            _cards.Controls.Add(_cardTodayRevenue);
            _cards.Controls.Add(_cardOutstanding);
            _cards.Controls.Add(_cardMonthNet);

            _lblFinancialHidden = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(0, 4, 0, 0)
            };

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // no clinic
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // toolbar
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // cards
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // hidden hint
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // spacer

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(_lblNoClinic, 0, 1);
            root.Controls.Add(toolbar, 0, 2);
            root.Controls.Add(_cards, 0, 3);
            root.Controls.Add(_lblFinancialHidden, 0, 4);

            Controls.Add(root);

            // ---------------- Auto refresh timer ----------------
            _timer = new System.Windows.Forms.Timer { Interval = AutoRefreshIntervalMs };
            _timer.Tick += OnTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "dashboard.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        private bool ShowFinancials => DashboardBLL.CanSeeFinancials();

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.DashboardView))
            {
                DenyAccess();
                UpdateButtons();
                return;
            }

            if (!HasClinic)
            {
                RenderSnapshot();
                UpdateButtons();
                return;
            }

            await RunSafeAsync(() => RefreshAsync(silent: false));

            StartTimerIfNeeded();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _timer.Stop();
                _timer.Tick -= OnTimerTick;
                _timer.Dispose();
            }

            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------
        //  Auto refresh
        // ------------------------------------------------------------------
        private void OnAutoRefreshChanged(object? sender, EventArgs e)
        {
            if (_chkAutoRefresh.Checked)
                StartTimerIfNeeded();
            else
                _timer.Stop();
        }

        private void StartTimerIfNeeded()
        {
            if (!HasClinic || IsDisposed || Disposing) return;

            if (_chkAutoRefresh.Checked)
                _timer.Start();
            else
                _timer.Stop();
        }

        private async void OnTimerTick(object? sender, EventArgs e)
        {
            // Background refresh: never show a message box.
            try
            {
                await RefreshAsync(silent: true);
            }
            catch (Exception ex)
            {
                Logger.Warn("Dashboard auto-refresh failed: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        //  Data
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task RefreshAsync(bool silent)
        {
            if (IsDisposed || Disposing) return;

            if (!HasClinic)
            {
                RenderSnapshot();
                UpdateButtons();
                return;
            }

            if (!Can(Permission.DashboardView))
            {
                if (!silent) DenyAccess();
                return;
            }

            if (_loading) return;

            _loading = true;
            UpdateButtons();

            try
            {
                ServiceResult<DashboardSnapshot> result = await DashboardBLL.GetAsync();

                if (IsDisposed || Disposing) return;

                if (!result.Success || result.Data == null)
                {
                    if (!silent) ShowWarning(result.Message);
                    else Logger.Warn("Dashboard auto-refresh failed: " + result.Message);
                    return;
                }

                _snapshot = result.Data;
                RenderSnapshot();
            }
            finally
            {
                _loading = false;
                UpdateButtons();
            }
        }

        /// <summary>Paints every card from the current snapshot (also used on a language switch).</summary>
        private void RenderSnapshot()
        {
            DashboardSnapshot? snapshot = _snapshot;
            bool showFinancials = ShowFinancials && HasClinic;

            _cardTodayRevenue.Visible = showFinancials;
            _cardOutstanding.Visible = showFinancials;
            _cardMonthNet.Visible = showFinancials;
            _lblFinancialHidden.Visible = HasClinic && !showFinancials;

            _lblNoClinic.Visible = !HasClinic;

            if (snapshot == null)
            {
                _cardTodayPatients.Value = "-";
                _cardPendingAppointments.Value = "-";
                _cardTodayInvoices.Value = "-";
                _cardTodayRevenue.Value = "-";
                _cardOutstanding.Value = "-";
                _cardMonthNet.Value = "-";
                _cardMonthNet.ValueColor = UiStyle.Maroon;
                _lblLastUpdated.Text = string.Empty;
                return;
            }

            _cardTodayPatients.Value = snapshot.TodayPatients.ToString(Localization.FormatCulture);
            _cardPendingAppointments.Value = snapshot.PendingAppointments.ToString(Localization.FormatCulture);
            _cardTodayInvoices.Value = snapshot.TodayInvoices.ToString(Localization.FormatCulture);

            if (showFinancials)
            {
                _cardTodayRevenue.Value = Localization.FormatMoney(snapshot.TodayRevenue);
                _cardOutstanding.Value = Localization.FormatMoney(snapshot.OutstandingAmount);
                _cardMonthNet.Value = Localization.FormatMoney(snapshot.MonthNetIncome);
                _cardMonthNet.ValueColor = snapshot.MonthNetIncome < 0m ? UiStyle.Danger : UiStyle.Maroon;
            }
            else
            {
                _cardTodayRevenue.Value = "-";
                _cardOutstanding.Value = "-";
                _cardMonthNet.Value = "-";
                _cardMonthNet.ValueColor = UiStyle.Maroon;
            }

            _lblLastUpdated.Text = L.T("dashboard.lastUpdated", Localization.FormatTime(snapshot.FetchedAt));
        }

        // ------------------------------------------------------------------
        //  State
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool ready = HasClinic && !_loading && Can(Permission.DashboardView);

            _btnRefresh.Enabled = ready;
            _chkAutoRefresh.Enabled = ready;

            if (!ready || !_chkAutoRefresh.Checked)
                _timer.Stop();
            else if (HasClinic && _chkAutoRefresh.Checked)
                _timer.Start();
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("dashboard.title");
            _lblNoClinic.Text = L.T("dashboard.noClinic");
            _lblFinancialHidden.Text = L.T("dashboard.financialHidden");

            _btnRefresh.Text = L.T("dashboard.refreshNow");
            _chkAutoRefresh.Text = L.T("dashboard.autoRefresh");

            _cardTodayPatients.Caption = L.T("dashboard.todayPatients");
            _cardPendingAppointments.Caption = L.T("dashboard.pendingAppointments");
            _cardTodayInvoices.Caption = L.T("dashboard.todayInvoices");
            _cardTodayRevenue.Caption = L.T("dashboard.todayRevenue");
            _cardOutstanding.Caption = L.T("dashboard.outstanding");
            _cardMonthNet.Caption = L.T("dashboard.monthlyNet");

            _cardTodayPatients.ApplyDirection();
            _cardPendingAppointments.ApplyDirection();
            _cardTodayInvoices.ApplyDirection();
            _cardTodayRevenue.ApplyDirection();
            _cardOutstanding.ApplyDirection();
            _cardMonthNet.ApplyDirection();

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _lblNoClinic.TextAlign = alignment;
            _lblLastUpdated.TextAlign = alignment;
            _lblFinancialHidden.TextAlign = alignment;

            _cards.FlowDirection = L.IsRtl
                ? FlowDirection.RightToLeft
                : FlowDirection.LeftToRight;

            RenderSnapshot();
            UpdateButtons();
        }
    }
}
