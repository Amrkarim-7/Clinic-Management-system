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
    /// Appointments module (schedule).
    ///
    ///  - grid of the appointments of the current clinic with server-side
    ///    infinite scroll (50 rows per chunk),
    ///  - filters: date (optional checkbox), doctor, status and a debounced
    ///    patient search (name / phone, parameterized LIKE),
    ///  - add / edit dialog, status buttons (check-in, complete, no-show, cancel)
    ///    and a "Create Invoice" hook for Phase 6,
    ///  - rows are color-coded by status (<see cref="AppointmentVisuals"/>),
    ///  - every rule (validation, double booking, permissions, audit log) lives
    ///    in <see cref="AppointmentBLL"/>; this screen only shows messages.
    /// </summary>
    public sealed class AppointmentsControl : BaseUserControl
    {
        /// <summary>Entry of the doctor filter combo ("All doctors" has DoctorId = null).</summary>
        private sealed class DoctorFilter
        {
            public int? DoctorId { get; init; }
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        /// <summary>Entry of the status filter combo ("All statuses" has Value = null).</summary>
        private sealed class StatusFilter
        {
            public string? Value { get; init; }
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        private readonly Label _lblTitle;
        private readonly Label _lblNoClinic;
        private readonly Label _lblDateFilter;
        private readonly Label _lblDateHint;
        private readonly DateTimePicker _dtpDate;
        private readonly Button _btnToday;
        private readonly ComboBox _cboDoctor;
        private readonly ComboBox _cboStatus;
        private readonly TextBox _txtSearch;
        private readonly Button _btnRefresh;
        private readonly Button _btnAdd;
        private readonly Button _btnEdit;
        private readonly Button _btnCheckIn;
        private readonly Button _btnComplete;
        private readonly Button _btnNoShow;
        private readonly Button _btnCancel;
        private readonly Button _btnInvoice;
        private readonly DataGridView _grid;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;
        private readonly System.Windows.Forms.Timer _searchTimer;

        private readonly DataGridViewTextBoxColumn _colDateTime = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPatient = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colPhone = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDoctor = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colVisitType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colExamType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colStatus = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colNotes = new DataGridViewTextBoxColumn();

        private readonly GridBehavior<Appointment> _behavior;

        private List<User>? _doctors;
        private bool _updatingFilters;

        public AppointmentsControl()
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
            _lblDateFilter = new Label { AutoSize = true, Margin = new Padding(0, 12, 6, 0) };
            UiStyle.StyleFieldLabel(_lblDateFilter);

            _dtpDate = new DateTimePicker
            {
                Width = 150,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = Localization.DatePattern,
                ShowCheckBox = true,
                Checked = true,
                Value = DateTime.Today,
                Margin = new Padding(0, 4, 10, 0)
            };
            UiStyle.StyleTextBox(_dtpDate);
            _dtpDate.ShowCheckBox = true;
            _dtpDate.Checked = true;
            _dtpDate.Value = DateTime.Today;
            _dtpDate.ValueChanged += OnFilterChanged;

            _btnToday = new RoundedButton { Text = L.T("common.today"), Width = 100, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleSecondaryButton(_btnToday);
            _btnToday.Click += OnTodayClick;

            _cboDoctor = new ComboBox { Width = 200, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleTextBox(_cboDoctor);
            _cboDoctor.SelectedIndexChanged += OnFilterChanged;

            _cboStatus = new ComboBox { Width = 160, Margin = new Padding(0, 4, 10, 0) };
            UiStyle.StyleTextBox(_cboStatus);
            _cboStatus.SelectedIndexChanged += OnFilterChanged;

            _lblDateHint = new Label { AutoSize = true, Margin = new Padding(0, 13, 0, 0) };
            UiStyle.StyleHintLabel(_lblDateHint);

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 4);
            filterRow.Controls.Add(_lblDateFilter);
            filterRow.Controls.Add(_dtpDate);
            filterRow.Controls.Add(_btnToday);
            filterRow.Controls.Add(_cboDoctor);
            filterRow.Controls.Add(_cboStatus);
            filterRow.Controls.Add(_lblDateHint);

            _txtSearch = new TextBox { Width = 320, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            // No search button: the list filters live while typing (350 ms debounce)
            // and on Enter. Only the refresh action is kept (it reloads data that
            // changed in another window and bypasses the debounce timer).
            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            var searchRow = UiStyle.CreateToolbar();
            searchRow.Margin = new Padding(0, 0, 0, 6);
            searchRow.Controls.Add(_txtSearch);
            searchRow.Controls.Add(_btnRefresh);

            // ---------------- Actions ----------------
            _btnAdd = new RoundedButton { Text = L.T("appointments.add"), Width = 150 };
            UiStyle.StylePrimaryButton(_btnAdd);
            _btnAdd.Click += OnAddClick;

            _btnEdit = new RoundedButton { Text = L.T("common.edit"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnEdit);
            _btnEdit.Click += OnEditClick;

            _btnCheckIn = new RoundedButton { Text = L.T("appointments.checkIn"), Width = 140 };
            UiStyle.StyleSecondaryButton(_btnCheckIn);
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
            actionRow.Controls.Add(_btnAdd);
            actionRow.Controls.Add(_btnEdit);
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

            ConfigureColumn(_colDateTime, "AppointmentDate", 13);
            ConfigureColumn(_colPatient, "PatientName", 19);
            ConfigureColumn(_colPhone, "PatientPhone", 12);
            ConfigureColumn(_colDoctor, "DoctorName", 16);
            ConfigureColumn(_colVisitType, "VisitType", 9);
            ConfigureColumn(_colExamType, "ExamType", 11);
            ConfigureColumn(_colStatus, "Status", 10);
            ConfigureColumn(_colNotes, "Notes", 10);

            UiStyle.CenterGridColumn(_colDateTime);
            UiStyle.CenterGridColumn(_colVisitType);
            UiStyle.CenterGridColumn(_colStatus);

            _grid.Columns.AddRange(_colDateTime, _colPatient, _colPhone, _colDoctor,
                _colVisitType, _colExamType, _colStatus, _colNotes);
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
            _behavior = new GridBehavior<Appointment>(
                _grid,
                LoadPageAsync,
                appointment => appointment.AppointmentID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += (_, _) =>
            {
                UpdateCountLabel();
                UpdateButtons();
            };
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type patient search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "appointments.title";

        private bool HasClinic => Session.ClinicID.HasValue && Session.ClinicID.Value > 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Can(Permission.AppointmentsView))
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

        /// <summary>Loads one chunk through the BLL (doctors are loaded first).</summary>
        private async Task<ServiceResult<PagedResult<Appointment>>> LoadPageAsync(int pageNumber)
        {
            await EnsureDoctorsAsync();

            return await AppointmentBLL.GetPageAsync(
                SelectedDateFilter(),
                SelectedDoctorFilter(),
                SelectedStatusFilter(),
                _txtSearch.Text,
                pageNumber);
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = _behavior.TotalCount <= 0
                ? L.T("appointments.noAppointments")
                : L.T("grid.rowsCount", _behavior.TotalCount);
        }

        private void SetLoadingMore(bool loading)
        {
            _lblLoadingMore.Text = loading ? L.T("grid.loadingMore") : string.Empty;
            _lblLoadingMore.Visible = loading;
        }

        /// <summary>Loads the active doctors once (filters + dialog share them).</summary>
        private async Task EnsureDoctorsAsync()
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

        private async Task ApplySearchAsync()
        {
            _searchTimer.Stop();
            await RunSafeAsync(LoadDataAsync);
        }

        private Appointment? SelectedAppointment()
        {
            return _behavior.SelectedItem;
        }

        // ------------------------------------------------------------------
        //  Filters
        // ------------------------------------------------------------------
        private DateTime? SelectedDateFilter()
        {
            return _dtpDate.Checked ? _dtpDate.Value.Date : (DateTime?)null;
        }

        private int? SelectedDoctorFilter()
        {
            return _cboDoctor.SelectedItem is DoctorFilter filter ? filter.DoctorId : (int?)null;
        }

        private string? SelectedStatusFilter()
        {
            return _cboStatus.SelectedItem is StatusFilter filter ? filter.Value : null;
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
                    Display = L.T("appointments.filterAllStatuses")
                });

                foreach (string status in AppointmentStatuses.All)
                {
                    _cboStatus.Items.Add(new StatusFilter
                    {
                        Value = status,
                        Display = L.T(AppointmentStatuses.ToDisplayKey(status))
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
                _dtpDate.Value = DateTime.Today;
                _dtpDate.Checked = true;
            }
            finally
            {
                _updatingFilters = false;
            }

            await ApplySearchAsync();
        }

        private void SetDateFilter(DateTime date)
        {
            _updatingFilters = true;
            try
            {
                _dtpDate.Value = date.Date;
                _dtpDate.Checked = true;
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
            bool canManage = hasClinic && Can(Permission.AppointmentsManage);
            bool canBill = Can(Permission.BillingCreate);
            Appointment? appointment = SelectedAppointment();

            _btnAdd.Enabled = canManage;
            _btnEdit.Enabled = canManage && appointment != null && !appointment.IsTerminal;

            _btnCheckIn.Enabled = canManage && appointment != null &&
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
            _txtSearch.Enabled = hasClinic;
            _dtpDate.Enabled = hasClinic;
            _btnToday.Enabled = hasClinic;
            _cboDoctor.Enabled = hasClinic;
            _cboStatus.Enabled = hasClinic;
        }

        private async void OnAddClick(object? sender, EventArgs e)
        {
            if (!Can(Permission.AppointmentsManage))
            {
                DenyAccess();
                return;
            }

            await RunBookingWizardAsync();
        }

        /// <summary>
        /// Full new-booking flow:
        ///   Step 1 – patient selection (PatientSearchStepForm, existing or new patient)
        ///   Step 2 – appointment details (AppointmentForm, patient locked)
        ///   Step 3 – invoice dialog (InvoiceWorkflow, optional / skippable)
        /// A new appointment always stays Booked, even when it is dated today:
        /// check-in is a manual action of this screen or the Daily Queue
        /// (<see cref="AppointmentBLL.CheckInAsync"/>).
        /// </summary>
        private async Task RunBookingWizardAsync()
        {
            // ---- Step 1: patient selection --------------------------------
            Patient? selectedPatient;
            using (var step1 = new PatientSearchStepForm())
            {
                if (step1.ShowDialog(this) != DialogResult.OK)
                    return; // user cancelled – nothing was created
                selectedPatient = step1.SelectedPatient;
            }

            if (selectedPatient == null) return;

            // ---- Step 2: appointment details (patient locked) -------------
            Appointment? savedAppointment;
            using (var apptForm = new AppointmentForm(null, selectedPatient))
            {
                // The patient panel is still present in AppointmentForm and
                // the preselectedPatient ctor arg locks the patient in by
                // pre-selecting it without blocking the control.
                if (apptForm.ShowDialog(this) != DialogResult.OK)
                    return; // cancelled – PatientSearchStepForm already returned OK,
                            // but no appointment was created so nothing to undo.
                savedAppointment = apptForm.SavedAppointment;
            }

            if (savedAppointment == null) return;

            // Make the new row visible whatever the current date filter is.
            SetDateFilter(savedAppointment.AppointmentDate.Date);

            // ---- Step 3: invoice dialog (optional) ------------------------
            if (Can(Permission.BillingCreate))
            {
                // The dialog is optional: closing it without saving leaves the
                // appointment Booked with no invoice, and an invoice can be
                // created later from this screen or the Daily Queue.
                await InvoiceWorkflow.EnsureInvoiceAsync(this, savedAppointment);
            }

            // Reload the grid to show the new row.
            await RunSafeAsync(LoadDataAsync);

            // The appointment is always saved as Booked (no automatic check-in).
            ShowSuccess(L.T("booking.appointmentSaved"));
        }

        private async void OnEditClick(object? sender, EventArgs e)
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

            if (appointment.IsTerminal)
            {
                ShowWarning(L.T("appointments.notEditable"));
                return;
            }

            using var form = new AppointmentForm(appointment);
            if (form.ShowDialog(this) != DialogResult.OK) return;

            await RunSafeAsync(LoadDataAsync);
            ShowSuccess(L.T("appointments.saved"));
        }

        private async void OnCheckInClick(object? sender, EventArgs e)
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

        private async Task ChangeStatusAsync(string status, string confirmKey)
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
        private async Task OpenInvoiceAsync(Appointment appointment)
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

            if (_grid.Rows[e.RowIndex].DataBoundItem is not Appointment appointment) return;

            if (e.ColumnIndex == _colDateTime.Index)
            {
                e.Value = Localization.FormatDateTime(appointment.AppointmentDate);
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
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("appointments.title");
            _lblNoClinic.Text = L.T("appointments.noClinic");

            _lblDateFilter.Text = L.T("appointments.filterDate");
            _lblDateHint.Text = L.T("appointments.dateFilterHint");
            _btnToday.Text = L.T("common.today");

            _txtSearch.PlaceholderText = L.T("appointments.searchPlaceholder");
            _btnRefresh.Text = L.T("common.refresh");

            _btnAdd.Text = L.T("appointments.add");
            _btnEdit.Text = L.T("common.edit");
            _btnCheckIn.Text = L.T("appointments.checkIn");
            _btnComplete.Text = L.T("appointments.markCompleted");
            _btnNoShow.Text = L.T("appointments.markNoShow");
            _btnCancel.Text = L.T("appointments.cancel");
            _btnInvoice.Text = L.T("appointments.createInvoice");

            _colDateTime.HeaderText = L.T("appointments.dateTime");
            _colPatient.HeaderText = L.T("appointments.patient");
            _colPhone.HeaderText = L.T("appointments.patientPhone");
            _colDoctor.HeaderText = L.T("appointments.doctor");
            _colVisitType.HeaderText = L.T("appointments.visitType");
            _colExamType.HeaderText = L.T("appointments.examType");
            _colStatus.HeaderText = L.T("appointments.status");
            _colNotes.HeaderText = L.T("appointments.notes");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;
            _lblNoClinic.TextAlign = alignment;

            BuildDoctorFilterItems();
            BuildStatusFilterItems();

            _lblNoClinic.Visible = !HasClinic;

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateCountLabel();
            UpdateButtons();
            _grid.Refresh();
        }
    }
}
