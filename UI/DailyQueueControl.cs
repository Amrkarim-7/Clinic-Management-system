using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Daily queue screen.
    ///
    ///  - lists today's appointments in time order (one clinic day is a short,
    ///    bounded list, so no paging is needed),
    ///  - "Check In" marks the patient as arrived (<see cref="AppointmentBLL.CheckInAsync"/>,
    ///    permission <see cref="Permission.QueueCheckIn"/>); the invoice dialog
    ///    is offered right after the check-in and connected in Phase 6,
    ///  - optional doctor filter, color-coded rows by status,
    ///  - the screen is usable by the Receptionist and the Doctor.
    /// </summary>
    public sealed class DailyQueueControl : BaseUserControl
    {
        /// <summary>Entry of the doctor filter combo ("All doctors" has DoctorId = null).</summary>
        private sealed class DoctorFilter
        {
            public int? DoctorId { get; init; }
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblDate;
        private readonly Label _lblDoctorFilter;
        private readonly ComboBox _cboDoctor;
        private readonly Button _btnRefresh;
        private readonly Button _btnCheckIn;
        private readonly Button _btnComplete;
        private readonly Button _btnNoShow;
        private readonly Button _btnCancel;
        private readonly Button _btnInvoice;
        private readonly DataGridView _grid;
        private readonly Label _lblCount;

        private readonly DataGridViewTextBoxColumn _colPosition = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colTime = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPatient = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPhone = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDoctor = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colStatus = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPayment = new DataGridViewTextBoxColumn();

        private List<User>? _doctors;
        private bool _loading;
        private bool _pendingReload;
        private bool _updatingFilters;
        private int _loadVersion;

        public DailyQueueControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 6)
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

            _lblDate = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                Margin = new Padding(0, 12, 18, 0)
            };

            _lblDoctorFilter = new Label { AutoSize = true, Margin = new Padding(0, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDoctorFilter);

            _cboDoctor = new ComboBox { Width = 210, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleTextBox(_cboDoctor);
            _cboDoctor.SelectedIndexChanged += async (_, _) =>
            {
                if (_updatingFilters) return;
                _loadVersion++;
                await RunSafeAsync(LoadDataAsync);
            };

            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 110, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 8);
            filterRow.Controls.Add(_lblDate);
            filterRow.Controls.Add(_lblDoctorFilter);
            filterRow.Controls.Add(_cboDoctor);
            filterRow.Controls.Add(_btnRefresh);

            // ---------------- Actions ----------------
            _btnCheckIn = new RoundedButton { Text = L.T("queue.checkIn"), Width = 130 };
            UiStyle.StylePrimaryButton(_btnCheckIn);
            _btnCheckIn.Click += OnCheckInClick;

            _btnComplete = new RoundedButton { Text = L.T("appointments.markCompleted"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnComplete);
            _btnComplete.Click += async (_, _) =>
                await ChangeStatusAsync(AppointmentStatuses.Completed, "appointments.completeConfirm");

            _btnNoShow = new RoundedButton { Text = L.T("appointments.markNoShow"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnNoShow);
            _btnNoShow.Click += async (_, _) =>
                await ChangeStatusAsync(AppointmentStatuses.NoShow, "appointments.noShowConfirm");

            _btnCancel = new RoundedButton { Text = L.T("appointments.cancel"), Width = 160 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.Click += async (_, _) =>
                await ChangeStatusAsync(AppointmentStatuses.Cancelled, "appointments.cancelConfirm");

            _btnInvoice = new RoundedButton { Text = L.T("appointments.createInvoice"), Width = 150 };
            UiStyle.StyleSecondaryButton(_btnInvoice);
            _btnInvoice.Click += OnInvoiceClick;

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 8);
            actionRow.Controls.Add(_btnCheckIn);
            actionRow.Controls.Add(_btnComplete);
            actionRow.Controls.Add(_btnNoShow);
            actionRow.Controls.Add(_btnCancel);
            actionRow.Controls.Add(_btnInvoice);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            // Unbound position column (#): the row order is the queue order.
            _colPosition.DataPropertyName = string.Empty;
            _colPosition.Name = "Position";
            _colPosition.ReadOnly = true;
            _colPosition.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            _colPosition.FillWeight = 6;
            _colPosition.SortMode = DataGridViewColumnSortMode.NotSortable;
            UiStyle.CenterGridColumn(_colPosition);

            ConfigureColumn(_colTime, "AppointmentDate", 11);
            ConfigureColumn(_colPatient, "PatientName", 24);
            ConfigureColumn(_colPhone, "PatientPhone", 14);
            ConfigureColumn(_colDoctor, "DoctorName", 18);
            ConfigureColumn(_colVisitType, "VisitType", 10);
            ConfigureColumn(_colStatus, "Status", 11);
            // Payment state of the visit (synced from its active invoice).
            ConfigureColumn(_colPayment, "InvoicePaymentStatus", 12);

            UiStyle.CenterGridColumn(_colTime);
            UiStyle.CenterGridColumn(_colVisitType);
            UiStyle.CenterGridColumn(_colStatus);
            UiStyle.CenterGridColumn(_colPayment);

            _grid.Columns.AddRange(_colPosition, _colTime, _colPatient, _colPhone,
                _colDoctor, _colVisitType, _colStatus, _colPayment);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            _lblCount = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(4, 10, 0, 0)
            };

            var countRow = UiStyle.CreateToolbar();
            countRow.Margin = new Padding(0, 6, 0, 0);
            countRow.Controls.Add(_lblCount);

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
            root.Controls.Add(filterRow, 0, 2);
            root.Controls.Add(actionRow, 0, 3);
            root.Controls.Add(_grid, 0, 4);
            root.Controls.Add(countRow, 0, 5);

            Controls.Add(root);
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "queue.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.QueueView))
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

        // ------------------------------------------------------------------
        //  Data
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadDataAsync()
        {
            if (!HasClinic) return;

            if (_loading)
            {
                _pendingReload = true;
                return;
            }

            int version = _loadVersion;

            _loading = true;
            try
            {
                await EnsureDoctorsAsync();

                ServiceResult<List<Appointment>> result = await AppointmentBLL
                    .GetDailyQueueAsync(DateTime.Today, SelectedDoctorFilter());

                if (version != _loadVersion) return;

                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                List<Appointment> items = result.Data ?? new List<Appointment>();
                _grid.DataSource = items;

                _lblCount.Text = items.Count == 0
                    ? L.T("queue.empty")
                    : L.T("grid.rowsCount", items.Count);

                UpdateDateLabel();
                UpdateButtons();
            }
            finally
            {
                _loading = false;
            }

            if (_pendingReload)
            {
                _pendingReload = false;
                await LoadDataAsync();
            }
        }

        private async System.Threading.Tasks.Task EnsureDoctorsAsync()
        {
            if (_doctors != null) return;

            ServiceResult<List<User>> result = await AppointmentBLL.GetDoctorsAsync();
            if (!result.Success)
            {
                ShowWarning(result.Message);
                _doctors = new List<User>();
            }
            else
            {
                _doctors = result.Data ?? new List<User>();
            }

            BuildDoctorFilterItems();
        }

        private Appointment? SelectedAppointment()
        {
            return _grid.CurrentRow?.DataBoundItem as Appointment;
        }

        private int? SelectedDoctorFilter()
        {
            return _cboDoctor.SelectedItem is DoctorFilter filter ? filter.DoctorId : (int?)null;
        }

        private void BuildDoctorFilterItems()
        {
            int? selected = SelectedDoctorFilter();

            _updatingFilters = true;
            try
            {
                _cboDoctor.Items.Clear();
                _cboDoctor.Items.Add(new DoctorFilter
                {
                    DoctorId = null,
                    Display = L.T("appointments.filterAllDoctors")
                });

                foreach (User doctor in _doctors ?? new List<User>())
                {
                    _cboDoctor.Items.Add(new DoctorFilter
                    {
                        DoctorId = doctor.UserID,
                        Display = doctor.DisplayName
                    });
                }

                int index = 0;
                if (selected.HasValue)
                {
                    for (int i = 0; i < _cboDoctor.Items.Count; i++)
                    {
                        if (_cboDoctor.Items[i] is DoctorFilter filter && filter.DoctorId == selected)
                        {
                            index = i;
                            break;
                        }
                    }
                }

                if (_cboDoctor.Items.Count > 0)
                    _cboDoctor.SelectedIndex = index;
            }
            finally
            {
                _updatingFilters = false;
            }
        }

        // ------------------------------------------------------------------
        //  Buttons
        // ------------------------------------------------------------------
        private void UpdateButtons()
        {
            bool hasClinic = HasClinic;
            bool canCheckIn = hasClinic && Can(Permission.QueueCheckIn);
            bool canManage = hasClinic && Can(Permission.AppointmentsManage);
            bool canBill = Can(Permission.BillingCreate);
            Appointment? appointment = SelectedAppointment();

            _btnCheckIn.Enabled = canCheckIn && appointment != null &&
                                  AppointmentBLL.CanTransition(appointment.Status, AppointmentStatuses.CheckedIn);

            _btnComplete.Enabled = canManage && appointment != null &&
                                   AppointmentBLL.CanTransition(appointment.Status, AppointmentStatuses.Completed);

            _btnNoShow.Enabled = canManage && appointment != null &&
                                 AppointmentBLL.CanTransition(appointment.Status, AppointmentStatuses.NoShow);

            _btnCancel.Enabled = canManage && appointment != null &&
                                 AppointmentBLL.CanTransition(appointment.Status, AppointmentStatuses.Cancelled);

            _btnInvoice.Visible = canBill;
            _btnInvoice.Enabled = hasClinic && appointment != null &&
                                  (appointment.IsCheckedIn || appointment.IsCompleted);

            _btnRefresh.Enabled = hasClinic;
            _cboDoctor.Enabled = hasClinic;
        }

        private async void OnCheckInClick(object? sender, EventArgs e)
        {
            Appointment? appointment = SelectedAppointment();
            if (appointment == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!Can(Permission.QueueCheckIn))
            {
                DenyAccess();
                return;
            }

            if (!Confirm(L.T("appointments.checkInConfirm", appointment.PatientName ?? string.Empty)))
                return;

            bool offerInvoice = false;

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await AppointmentBLL.CheckInAsync(appointment.AppointmentID);
                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(result.Message);

                offerInvoice = Can(Permission.BillingCreate) &&
                               Confirm(L.T("appointments.openInvoiceNow", appointment.PatientName ?? string.Empty));

                await LoadDataAsync();
            });

            if (offerInvoice)
                await OpenInvoiceAsync(appointment);
        }

        private async System.Threading.Tasks.Task ChangeStatusAsync(string status, string confirmKey)
        {
            Appointment? appointment = SelectedAppointment();
            if (appointment == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!Can(Permission.AppointmentsManage))
            {
                DenyAccess();
                return;
            }

            if (!Confirm(L.T(confirmKey, appointment.PatientName ?? string.Empty)))
                return;

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await AppointmentBLL.ChangeStatusAsync(appointment.AppointmentID, status);
                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(result.Message);
                await LoadDataAsync();
            });
        }

        private async void OnInvoiceClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.BillingCreate))
            {
                DenyAccess();
                return;
            }

            Appointment? appointment = SelectedAppointment();
            if (appointment == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!appointment.IsCheckedIn && !appointment.IsCompleted)
            {
                ShowWarning(L.T("appointments.checkInFirst"));
                return;
            }

            await OpenInvoiceAsync(appointment);
        }

        /// <summary>
        /// Invoice hook: returns the existing invoice of the appointment or opens
        /// <see cref="InvoiceForm"/> for it, then offers the A4 preview.
        /// </summary>
        private async System.Threading.Tasks.Task OpenInvoiceAsync(Appointment appointment)
        {
            await RunSafeAsync(async () =>
            {
                InvoiceHookResult hook = await InvoiceWorkflow.EnsureInvoiceAsync(this, appointment);

                if (hook.Failed)
                {
                    ShowWarning(hook.Message);
                    return;
                }

                if (hook.Cancelled || hook.Invoice == null) return;

                if (hook.Created)
                    ShowSuccess(hook.Message);
                else if (!string.IsNullOrEmpty(hook.Message))
                    ShowInfo(hook.Message);

                if (!Confirm(L.T("billing.printNow"))) return;

                ServiceResult preview = await InvoiceWorkflow.ShowPreviewAsync(hook.Invoice, false, this);
                if (!preview.Success)
                    ShowWarning(preview.Message);
            });

            // Any invoice action (creation / payment) changes the payment status
            // column, so the queue is always reloaded afterwards.
            await RunSafeAsync(LoadDataAsync);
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

            if (_grid.Rows[e.RowIndex].DataBoundItem is not Appointment appointment) return;

            if (e.ColumnIndex == _colPosition.Index)
            {
                e.Value = (e.RowIndex + 1).ToString(Localization.FormatCulture);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colTime.Index)
            {
                e.Value = Localization.FormatTime(appointment.AppointmentDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colVisitType.Index)
            {
                e.Value = L.T(appointment.VisitTypeDisplayKey);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colStatus.Index)
            {
                e.Value = L.T(appointment.StatusDisplayKey);
                e.FormattingApplied = true;
            }

            if (e.CellStyle == null) return;

            Color background = AppointmentVisuals.RowBackColor(appointment.Status);
            if (background != Color.Empty)
                e.CellStyle.BackColor = background;

            e.CellStyle.ForeColor = AppointmentVisuals.RowForeColor(appointment.Status);

            if (e.ColumnIndex == _colStatus.Index)
                e.CellStyle.Font = UiStyle.BoldFont;

            // Payment status column: localized text and its own colour so it is
            // never hidden by the appointment status row colour. "No invoice"
            // keeps the row colour and uses muted text.
            if (e.ColumnIndex == _colPayment.Index)
            {
                e.Value = L.T(appointment.InvoicePaymentStatusDisplayKey);
                e.FormattingApplied = true;
                e.CellStyle.Font = UiStyle.BoldFont;

                Color paymentBack = InvoiceVisuals.RowBackColor(appointment.InvoicePaymentStatus);
                if (paymentBack != Color.Empty)
                    e.CellStyle.BackColor = paymentBack;

                if (!appointment.HasInvoice)
                    e.CellStyle.ForeColor = UiStyle.TextMuted;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("queue.title");
            _lblNoClinic.Text = L.T("appointments.noClinic");
            _lblDoctorFilter.Text = L.T("appointments.filterDoctor");
            _btnRefresh.Text = L.T("common.refresh");

            _btnCheckIn.Text = L.T("queue.checkIn");
            _btnComplete.Text = L.T("appointments.markCompleted");
            _btnNoShow.Text = L.T("appointments.markNoShow");
            _btnCancel.Text = L.T("appointments.cancel");
            _btnInvoice.Text = L.T("appointments.createInvoice");

            _colPosition.HeaderText = L.T("appointments.queuePosition");
            _colTime.HeaderText = L.T("appointments.time");
            _colPatient.HeaderText = L.T("appointments.patient");
            _colPhone.HeaderText = L.T("appointments.patientPhone");
            _colDoctor.HeaderText = L.T("appointments.doctor");
            _colVisitType.HeaderText = L.T("appointments.visitType");
            _colStatus.HeaderText = L.T("appointments.status");
            _colPayment.HeaderText = L.T("queue.paymentStatus");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            _lblNoClinic.TextAlign = alignment;

            BuildDoctorFilterItems();
            UpdateDateLabel();

            _lblNoClinic.Visible = !HasClinic;
            _grid.Refresh();
            UpdateButtons();
        }

        private void UpdateDateLabel()
        {
            _lblDate.Text = L.T("appointments.queueToday", Localization.FormatDate(DateTime.Today));
        }
    }
}
