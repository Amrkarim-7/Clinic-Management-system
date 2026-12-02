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
    /// Add / edit appointment dialog.
    ///
    ///  - the patient is picked with a search box (name / phone) that lists the
    ///    matching patients of the current clinic,
    ///  - the doctor is chosen from the active doctors of the clinic,
    ///  - the date and the time are picked separately (15-minute slots),
    ///  - the visit type (New / FollowUp), the examination type and the notes are
    ///    optional; the visit type always has a value,
    ///  - <see cref="AppointmentBLL"/> validates everything again (required
    ///    fields, date range, double booking) — the dialog only shows the
    ///    localized error message and never touches SQL.
    /// </summary>
    public sealed class AppointmentForm : Form
    {
        /// <summary>Localized entry of the patient search list.</summary>
        private sealed class PatientChoice
        {
            public Patient Patient { get; init; } = new Patient();

            public override string ToString()
            {
                string phone = string.IsNullOrWhiteSpace(Patient.Phone)
                    ? string.Empty
                    : " - " + Patient.Phone;

                string age = Patient.DateOfBirth == default
                    ? string.Empty
                    : " (" + L.T("patients.ageYears", Patient.Age) + ")";

                return Patient.FullName + phone + age;
            }
        }

        /// <summary>Localized entry of the doctor combo box.</summary>
        private sealed class DoctorChoice
        {
            public User Doctor { get; init; } = new User();

            public override string ToString() => Doctor.DisplayName;
        }

        /// <summary>Localized entry of the visit type combo box.</summary>
        private sealed class VisitTypeChoice
        {
            public string Value { get; init; } = VisitTypes.New;
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        /// <summary>
        /// One entry of the time combo box. The entry is built by
        /// <see cref="SlotService"/>: free, booked (with the patient name), past or
        /// day off. Only a free slot (or the stored time of the appointment being
        /// edited) can be selected.
        /// </summary>
        private sealed class SlotChoice
        {
            public ClinicSlot Slot { get; init; } = new ClinicSlot();

            /// <summary>True for the stored time of this appointment or an unusual legacy time.</summary>
            public bool IsStoredTime { get; init; }

            public bool Selectable => Slot.IsFree || IsStoredTime;

            public override string ToString()
            {
                if (Slot.IsDayOff)
                    return L.T("slots.status.dayOff");

                string time = Localization.FormatTime(Slot.StartTime);

                if (Slot.IsBooked)
                {
                    string text = string.IsNullOrWhiteSpace(Slot.PatientName)
                        ? L.T("slots.status.booked")
                        : L.T("slots.bookedWith", Slot.PatientName);

                    return time + "  -  " + text;
                }

                string status = Slot.IsPast ? L.T("slots.status.past") : L.T("slots.status.free");
                return time + "  -  " + status;
            }
        }

        private readonly Appointment _appointment;
        private readonly bool _isNew;

        private Patient? _selectedPatient;
        private List<User> _doctors = new List<User>();
        private bool _doctorsLoaded;
        private bool _busy;
        private bool _updatingCombos;

        /// <summary>Slots of the selected doctor / day, built by <see cref="SlotService"/>.</summary>
        private ClinicDaySlots? _daySlots;

        /// <summary>Prevents the date picker / doctor change from reloading while a load is running.</summary>
        private bool _loadingSlots;

        /// <summary>True while the smart default moves the date picker to another day.</summary>
        private bool _applyingSuggestion;

        /// <summary>True once the dialog finished its first load.</summary>
        private bool _initialized;

        /// <summary>Last selectable combo index, restored when a blocked entry is clicked.</summary>
        private int _lastValidTimeIndex = -1;

        /// <summary>Debounce timer of the live patient search (350 ms).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        /// <summary>Guards the patient list against a stale (slower) search response.</summary>
        private int _searchVersion;

        private readonly Label _lblTitle;
        private readonly Label _lblPatient;
        private readonly Label _lblDoctor;
        private readonly Label _lblDate;
        private readonly Label _lblTime;
        private readonly Label _lblVisitType;
        private readonly Label _lblExamType;
        private readonly Label _lblNotes;
        private readonly Label _lblSelected;
        private readonly Label _lblHint;
        private readonly Label _lblError;

        private readonly Label[] _fieldLabels;

        private readonly TextBox _txtPatientSearch;
        private readonly ListBox _lstPatients;
        private readonly ComboBox _cboDoctor;
        private readonly DateTimePicker _dtpDate;
        private readonly ComboBox _cboTime;
        private readonly ComboBox _cboVisitType;
        private readonly TextBox _txtExamType;
        private readonly TextBox _txtNotes;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        /// <summary>
        /// Creates the dialog. Pass null to schedule a new appointment; a
        /// preselected patient can be supplied by the caller.
        /// </summary>
        public AppointmentForm(Appointment? appointment, Patient? preselectedPatient = null)
        {
            _isNew = appointment == null || appointment.AppointmentID <= 0;
            _appointment = appointment == null
                ? new Appointment
                {
                    VisitType = VisitTypes.New,
                    Status = AppointmentStatuses.Booked,
                    AppointmentDate = DefaultSlot()
                }
                : Copy(appointment);

            _selectedPatient = preselectedPatient;

            if (!_isNew && _selectedPatient == null && _appointment.PatientID > 0)
            {
                // Light summary: the dialog only needs the name / phone / age of
                // an already saved appointment (no extra query).
                _selectedPatient = new Patient
                {
                    PatientID = _appointment.PatientID,
                    FullName = _appointment.PatientName ?? string.Empty,
                    Phone = _appointment.PatientPhone
                };
            }

            Text = L.T(_isNew ? "appointments.add" : "appointments.edit");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(790, 700);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 58,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = Text,
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            // ---------------- Field labels ----------------
            _lblPatient = CreateFieldLabel();
            _lblDoctor = CreateFieldLabel();
            _lblDate = CreateFieldLabel();
            _lblTime = CreateFieldLabel();
            _lblVisitType = CreateFieldLabel();
            _lblExamType = CreateFieldLabel();
            _lblNotes = CreateFieldLabel();

            _fieldLabels = new[]
            {
                _lblPatient, _lblDoctor, _lblDate, _lblTime, _lblVisitType, _lblExamType, _lblNotes
            };

            // ---------------- Patient picker ----------------
            // Live search: results update while typing (350 ms debounce), no button.
            _txtPatientSearch = new TextBox { Width = 380, Margin = new Padding(0, 3, 8, 0) };
            UiStyle.StyleTextBox(_txtPatientSearch);
            _txtPatientSearch.TextChanged += OnPatientSearchTextChanged;
            _txtPatientSearch.KeyDown += OnPatientSearchKeyDown;

            var searchRow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                AutoScroll = false,
                Margin = new Padding(0),
                BackColor = Color.Transparent
            };
            searchRow.Controls.Add(_txtPatientSearch);

            _lstPatients = new ListBox
            {
                Dock = DockStyle.Fill,
                IntegralHeight = false,
                BorderStyle = BorderStyle.FixedSingle,
                Font = UiStyle.DefaultFont,
                BackColor = UiStyle.White,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 2, 0, 6)
            };
            _lstPatients.SelectedIndexChanged += OnPatientSelected;

            _lblSelected = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                BackColor = UiStyle.MaroonSoft,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 0, 0, 6)
            };

            // ---------------- Other inputs ----------------
            _cboDoctor = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cboDoctor);

            _dtpDate = new DateTimePicker { Dock = DockStyle.Fill, Margin = new Padding(0) };
            UiStyle.StyleTextBox(_dtpDate);

            _cboTime = new ComboBox
            {
                Dock = DockStyle.Fill,
                DrawMode = DrawMode.OwnerDrawFixed,
                IntegralHeight = false,
                DropDownHeight = 260
            };
            UiStyle.StyleTextBox(_cboTime);
            _cboTime.DrawItem += OnTimeDrawItem;
            _cboTime.SelectedIndexChanged += OnTimeSelected;

            _cboDoctor.SelectedIndexChanged += OnDoctorChanged;
            _dtpDate.ValueChanged += OnDateChanged;

            _cboVisitType = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cboVisitType);

            _txtExamType = new TextBox { Dock = DockStyle.Fill, MaxLength = AppointmentBLL.MaxExamTypeLength };
            UiStyle.StyleTextBox(_txtExamType);

            _txtNotes = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true,
                MaxLength = AppointmentBLL.MaxNotesLength
            };
            UiStyle.StyleTextBox(_txtNotes);

            _lblHint = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            _lblError = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 120 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            // ---------------- Layout ----------------
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 11,
                Padding = new Padding(24, 12, 24, 12),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));   // patient search
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 154F));  // patient list
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));   // selected patient
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // doctor
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // date
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // time
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));   // slot hint
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // visit type
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // exam type
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 92F));   // notes
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));   // error

            body.Controls.Add(_lblPatient, 0, 0);
            body.Controls.Add(searchRow, 1, 0);
            body.Controls.Add(_lstPatients, 0, 1);
            body.SetColumnSpan(_lstPatients, 2);
            body.Controls.Add(_lblSelected, 0, 2);
            body.SetColumnSpan(_lblSelected, 2);
            body.Controls.Add(_lblDoctor, 0, 3);
            body.Controls.Add(_cboDoctor, 1, 3);
            body.Controls.Add(_lblDate, 0, 4);
            body.Controls.Add(_dtpDate, 1, 4);
            body.Controls.Add(_lblTime, 0, 5);
            body.Controls.Add(_cboTime, 1, 5);
            body.Controls.Add(_lblHint, 0, 6);
            body.SetColumnSpan(_lblHint, 2);
            body.Controls.Add(_lblVisitType, 0, 7);
            body.Controls.Add(_cboVisitType, 1, 7);
            body.Controls.Add(_lblExamType, 0, 8);
            body.Controls.Add(_txtExamType, 1, 8);
            body.Controls.Add(_lblNotes, 0, 9);
            body.Controls.Add(_txtNotes, 1, 9);
            body.Controls.Add(_lblError, 0, 10);
            body.SetColumnSpan(_lblError, 2);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // ---------------- Initial values ----------------
            // The range is wide on purpose: editing an old appointment must not
            // throw; the BLL decides which dates may be saved.
            _dtpDate.MinDate = new DateTime(2000, 1, 1);
            _dtpDate.MaxDate = new DateTime(2100, 12, 31);
            _dtpDate.Value = _appointment.AppointmentDate.Date;

            _txtExamType.Text = _appointment.ExamType ?? string.Empty;
            _txtNotes.Text = _appointment.Notes ?? string.Empty;

            ApplyLanguage();
            UpdateSelectedPatientLabel();

            // Debounced live search timer (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnPatientSearchTimerTick;
        }

        /// <summary>The appointment after a successful save.</summary>
        public Appointment? SavedAppointment { get; private set; }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            await RunSafeAsync(async () =>
            {
                await LoadDoctorsAsync();
                await SearchPatientsAsync();
            });

            _initialized = true;

            // Smart default: day off / day over / fully booked -> nearest free day.
            await RunSafeAsync(() => LoadSlotsAsync(true));

            _txtPatientSearch.Focus();
        }

        // ------------------------------------------------------------------
        //  Data loading
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadDoctorsAsync()
        {
            ServiceResult<List<User>> result = await AppointmentBLL.GetDoctorsAsync();

            if (!result.Success)
            {
                _lblError.Text = result.Message;
                return;
            }

            _doctors = result.Data ?? new List<User>();
            _doctorsLoaded = true;
            BuildDoctorItems();
        }

        private async System.Threading.Tasks.Task SearchPatientsAsync()
        {
            // A newer keystroke invalidates the query that is still running.
            int version = ++_searchVersion;

            ServiceResult<List<Patient>> result = await AppointmentBLL.SearchPatientsAsync(_txtPatientSearch.Text);

            // The search text changed while this query ran: drop the result.
            if (version != _searchVersion) return;

            if (!result.Success)
            {
                _lblError.Text = result.Message;
                return;
            }

            _lstPatients.BeginUpdate();
            try
            {
                _lstPatients.Items.Clear();
                foreach (Patient patient in result.Data ?? new List<Patient>())
                    _lstPatients.Items.Add(new PatientChoice { Patient = patient });
            }
            finally
            {
                _lstPatients.EndUpdate();
            }

            // Keep the current choice visible when it is part of the results.
            if (_selectedPatient != null)
                SelectPatientInList(_selectedPatient.PatientID);
        }

        private async System.Threading.Tasks.Task RunSafeAsync(Func<System.Threading.Tasks.Task> operation)
        {
            SetBusy(true);
            try
            {
                await operation();
            }
            catch (Exception ex)
            {
                Logger.Error("Appointment dialog operation failed.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (_selectedPatient == null || _selectedPatient.PatientID <= 0)
            {
                _lblError.Text = L.T("appointments.validation.patientRequired");
                return;
            }

            int doctorId = SelectedDoctorId() ?? 0;
            if (doctorId <= 0)
            {
                _lblError.Text = L.T("appointments.validation.doctorRequired");
                return;
            }

            SlotChoice? slotChoice = SelectedSlotChoice();
            if (slotChoice == null || !slotChoice.Selectable)
            {
                _lblError.Text = L.T("slots.timeRequired");
                return;
            }

            TimeSpan time = slotChoice.Slot.StartTime;
            DateTime dateTime = _dtpDate.Value.Date.Add(time);

            Appointment appointment = new Appointment
            {
                AppointmentID = _appointment.AppointmentID,
                ClinicID = _appointment.ClinicID,
                PatientID = _selectedPatient.PatientID,
                PatientName = _selectedPatient.FullName,
                PatientPhone = _selectedPatient.Phone,
                DoctorID = doctorId,
                AppointmentDate = dateTime,
                VisitType = SelectedVisitType(),
                ExamType = _txtExamType.Text,
                Status = _appointment.Status,
                Notes = _txtNotes.Text
            };

            // Same validation as the BLL, shown inline before touching the database.
            ServiceResult validation = AppointmentBLL.Validate(
                appointment,
                _isNew ? null : _appointment.AppointmentDate);

            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                return;
            }

            SetBusy(true);
            try
            {
                if (_isNew)
                {
                    ServiceResult<Appointment> created = await AppointmentBLL.CreateAsync(appointment);
                    if (!created.Success)
                    {
                        _lblError.Text = created.Message;
                        return;
                    }

                    SavedAppointment = created.Data;
                }
                else
                {
                    ServiceResult updated = await AppointmentBLL.UpdateAsync(appointment);
                    if (!updated.Success)
                    {
                        _lblError.Text = updated.Message;
                        return;
                    }

                    SavedAppointment = appointment;
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the appointment failed unexpectedly.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        // ------------------------------------------------------------------
        //  Combo helpers
        // ------------------------------------------------------------------
        private void BuildDoctorItems()
        {
            if (_cboDoctor == null) return;

            int? selected = SelectedDoctorId();

            _updatingCombos = true;
            try
            {
                _cboDoctor.Items.Clear();
                foreach (User doctor in _doctors)
                    _cboDoctor.Items.Add(new DoctorChoice { Doctor = doctor });

                if (_doctors.Count == 0)
                {
                    _cboDoctor.Enabled = false;
                    if (_doctorsLoaded)
                        _lblError.Text = L.T("appointments.noDoctors");
                    return;
                }

                _cboDoctor.Enabled = true;

                if (selected.HasValue)
                {
                    SelectDoctor(selected.Value);
                    return;
                }

                // A new appointment of a Doctor defaults to himself.
                if (_isNew && Session.CurrentUser != null && Session.CurrentUser.IsDoctor)
                {
                    SelectDoctor(Session.CurrentUser.UserID);
                    return;
                }

                _cboDoctor.SelectedIndex = 0;
            }
            finally
            {
                _updatingCombos = false;
            }
        }

        private void BuildVisitTypeItems()
        {
            if (_cboVisitType == null) return;

            string selected = SelectedVisitType();

            _updatingCombos = true;
            try
            {
                _cboVisitType.Items.Clear();
                foreach (string visitType in VisitTypes.All)
                {
                    _cboVisitType.Items.Add(new VisitTypeChoice
                    {
                        Value = visitType,
                        Display = L.T(VisitTypes.ToDisplayKey(visitType))
                    });
                }

                SelectVisitType(selected);
            }
            finally
            {
                _updatingCombos = false;
            }
        }

        // ------------------------------------------------------------------
        //  Slots (single source of truth: SlotService)
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads the slots of the selected doctor / day. When
        /// <paramref name="applySmartDefault"/> is true and the requested day is a
        /// day off, already over or fully booked, the date picker moves to the
        /// nearest next day with a free slot and the reason is shown.
        /// </summary>
        private async System.Threading.Tasks.Task LoadSlotsAsync(bool applySmartDefault)
        {
            if (_cboTime == null || _loadingSlots) return;

            int doctorId = SelectedDoctorId() ?? 0;
            if (doctorId <= 0)
            {
                _daySlots = null;
                _updatingCombos = true;
                try
                {
                    _cboTime.Items.Clear();
                    _lastValidTimeIndex = -1;
                }
                finally
                {
                    _updatingCombos = false;
                }
                return;
            }

            _loadingSlots = true;
            try
            {
                _lblError.Text = string.Empty;
                DateTime date = _dtpDate.Value.Date;

                if (applySmartDefault)
                {
                    ServiceResult<SlotSearchResult> suggestion =
                        await SlotService.SuggestAsync(date, doctorId);

                    if (!suggestion.Success)
                    {
                        _lblHint.Text = suggestion.Message;
                    }
                    else if (suggestion.Data != null)
                    {
                        SlotSearchResult search = suggestion.Data;

                        if (search.HasSuggestion && search.Suggested != null)
                        {
                            _applyingSuggestion = true;
                            try
                            {
                                _dtpDate.Value = search.Suggested.Date.Date;
                            }
                            finally
                            {
                                _applyingSuggestion = false;
                            }

                            date = search.Suggested.Date.Date;
                        }

                        if (search.Suggested != null)
                        {
                            _daySlots = search.Suggested;
                            BuildTimeItems(search.Suggested, keepStoredTime: !_isNew);
                            SetSlotHint(search.ReasonKey != null
                                ? L.T(search.ReasonKey)
                                : DescribeDay(search.Suggested));
                            return;
                        }

                        // No free day inside the search window.
                        _daySlots = search.Original;
                        BuildTimeItems(search.Original, keepStoredTime: !_isNew);
                        SetSlotHint(L.T("slots.noSuggestion"));
                        return;
                    }
                }

                ServiceResult<ClinicDaySlots> result = await SlotService.GetSlotsAsync(date, doctorId);
                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                _daySlots = result.Data;
                BuildTimeItems(_daySlots, keepStoredTime: !_isNew);
                SetSlotHint(DescribeDay(_daySlots));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the appointment slots.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                _loadingSlots = false;
            }
        }

        /// <summary>Fills the time combo box from a day built by SlotService.</summary>
        private void BuildTimeItems(ClinicDaySlots? day, bool keepStoredTime)
        {
            if (_cboTime == null) return;

            TimeSpan stored = keepStoredTime ? _appointment.AppointmentDate.TimeOfDay : default(TimeSpan);
            TimeSpan? previous = SelectedSlotChoice()?.Slot.StartTime;

            _updatingCombos = true;
            _lastValidTimeIndex = -1;
            try
            {
                _cboTime.Items.Clear();

                if (day == null || day.IsDayOff || day.Slots.Count == 0)
                {
                    _cboTime.Items.Add(new SlotChoice
                    {
                        Slot = new ClinicSlot
                        {
                            Date = day?.Date ?? _dtpDate.Value.Date,
                            Status = SlotStatus.DayOff
                        }
                    });
                    _cboTime.SelectedIndex = -1;
                    return;
                }

                var choices = new List<SlotChoice>();
                bool storedFound = false;

                foreach (ClinicSlot slot in day.Slots)
                {
                    bool sameTime = keepStoredTime && stored != default(TimeSpan) &&
                                    slot.StartTime == stored;

                    // The stored time stays selectable only when it is still free
                    // or when it is occupied by this very appointment.
                    bool isStored = sameTime &&
                        (slot.IsFree ||
                         (_appointment.AppointmentID > 0 &&
                          slot.AppointmentID == _appointment.AppointmentID));

                    if (sameTime) storedFound = true;

                    choices.Add(new SlotChoice { Slot = slot, IsStoredTime = isStored });
                }

                // Keep an unusual legacy time that is not on the slot grid.
                if (keepStoredTime && stored != default(TimeSpan) && !storedFound)
                {
                    choices.Add(new SlotChoice
                    {
                        Slot = new ClinicSlot
                        {
                            ClinicID = day.ClinicID,
                            DoctorID = day.DoctorID,
                            Date = day.Date,
                            StartTime = stored,
                            EndTime = stored.Add(TimeSpan.FromMinutes(day.SlotMinutes)),
                            Status = SlotStatus.Free
                        },
                        IsStoredTime = true
                    });
                }

                choices.Sort((left, right) => left.Slot.StartTime.CompareTo(right.Slot.StartTime));

                foreach (SlotChoice choice in choices)
                    _cboTime.Items.Add(choice);

                int target = -1;

                // 1) the stored time of the appointment being edited,
                // 2) the previously selected time when it is still free,
                // 3) the first free slot of the day.
                for (int index = 0; index < _cboTime.Items.Count; index++)
                {
                    if (_cboTime.Items[index] is SlotChoice choice && choice.IsStoredTime)
                    {
                        target = index;
                        break;
                    }
                }

                if (target < 0 && previous.HasValue)
                {
                    for (int index = 0; index < _cboTime.Items.Count; index++)
                    {
                        if (_cboTime.Items[index] is SlotChoice choice &&
                            choice.Selectable && choice.Slot.StartTime == previous.Value)
                        {
                            target = index;
                            break;
                        }
                    }
                }

                if (target < 0)
                {
                    for (int index = 0; index < _cboTime.Items.Count; index++)
                    {
                        if (_cboTime.Items[index] is SlotChoice choice && choice.Selectable)
                        {
                            target = index;
                            break;
                        }
                    }
                }

                _cboTime.SelectedIndex = target;
                _lastValidTimeIndex = target;
            }
            finally
            {
                _updatingCombos = false;
            }
        }

        /// <summary>One-line explanation of the loaded day (free count / day off / full).</summary>
        private static string DescribeDay(ClinicDaySlots? day)
        {
            if (day == null) return string.Empty;
            if (day.IsDayOff) return L.T("slots.dayOffHint");
            if (!day.HasFreeSlot) return L.T("slots.noFreeSlot");
            return L.T("slots.daySummary", day.FreeCount, day.Slots.Count);
        }

        private void SetSlotHint(string? text)
        {
            if (_lblHint == null) return;
            _lblHint.Text = text ?? string.Empty;
            _lblHint.ForeColor = UiStyle.TextMuted;
        }

        /// <summary>Repaints the owner-drawn time list after a language change.</summary>
        private void RefreshTimeItems()
        {
            if (_cboTime == null) return;

            _cboTime.Refresh();

            if (_daySlots != null)
                SetSlotHint(DescribeDay(_daySlots));
        }

        private void SelectDoctor(int userId)
        {
            for (int index = 0; index < _cboDoctor.Items.Count; index++)
            {
                if (_cboDoctor.Items[index] is DoctorChoice choice && choice.Doctor.UserID == userId)
                {
                    _cboDoctor.SelectedIndex = index;
                    return;
                }
            }

            if (_cboDoctor.Items.Count > 0)
                _cboDoctor.SelectedIndex = 0;
        }

        private void SelectVisitType(string? visitType)
        {
            string value = string.Equals(visitType, VisitTypes.FollowUp, StringComparison.OrdinalIgnoreCase)
                ? VisitTypes.FollowUp
                : VisitTypes.New;

            for (int index = 0; index < _cboVisitType.Items.Count; index++)
            {
                if (_cboVisitType.Items[index] is VisitTypeChoice choice &&
                    string.Equals(choice.Value, value, StringComparison.Ordinal))
                {
                    _cboVisitType.SelectedIndex = index;
                    return;
                }
            }

            if (_cboVisitType.Items.Count > 0)
                _cboVisitType.SelectedIndex = 0;
        }

        private void SelectPatientInList(int patientId)
        {
            for (int index = 0; index < _lstPatients.Items.Count; index++)
            {
                if (_lstPatients.Items[index] is PatientChoice choice &&
                    choice.Patient.PatientID == patientId)
                {
                    _lstPatients.SelectedIndex = index;
                    return;
                }
            }
        }

        private int? SelectedDoctorId()
        {
            return _cboDoctor.SelectedItem is DoctorChoice choice ? choice.Doctor.UserID : (int?)null;
        }

        private string SelectedVisitType()
        {
            return _cboVisitType.SelectedItem is VisitTypeChoice choice
                ? choice.Value
                : VisitTypes.New;
        }

        private SlotChoice? SelectedSlotChoice()
        {
            return _cboTime.SelectedItem as SlotChoice;
        }

        // ------------------------------------------------------------------
        //  Events
        // ------------------------------------------------------------------
        private void OnPatientSelected(object? sender, EventArgs e)
        {
            if (_updatingCombos) return;
            if (_lstPatients.SelectedItem is not PatientChoice choice) return;

            _selectedPatient = choice.Patient;
            UpdateSelectedPatientLabel();
        }

        private async void OnPatientSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            await SearchPatientsSafeAsync();
        }

        /// <summary>Restarts the 350 ms debounce on every keystroke (no search button).</summary>
        private void OnPatientSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnPatientSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await SearchPatientsSafeAsync();
        }

        /// <summary>
        /// Live-search wrapper: unlike <see cref="RunSafeAsync"/> it does NOT toggle
        /// the busy state, because disabling the search box would steal the focus
        /// from the user while he is still typing.
        /// </summary>
        private async System.Threading.Tasks.Task SearchPatientsSafeAsync()
        {
            try
            {
                await SearchPatientsAsync();
            }
            catch (Exception ex)
            {
                Logger.Error("Appointment patient search failed.", ex);
                _lblError.Text = L.T("msg.error");
            }
        }

        /// <summary>Reloads the slots when the doctor changes.</summary>
        private async void OnDoctorChanged(object? sender, EventArgs e)
        {
            if (_updatingCombos || !_initialized || _busy || _loadingSlots) return;

            await RunSafeAsync(() => LoadSlotsAsync(false));
        }

        /// <summary>Reloads the slots when the day changes.</summary>
        private async void OnDateChanged(object? sender, EventArgs e)
        {
            if (_applyingSuggestion || !_initialized || _busy || _loadingSlots) return;

            await RunSafeAsync(() => LoadSlotsAsync(false));
        }

        /// <summary>Blocks booked / past / day-off entries and keeps the last free time.</summary>
        private void OnTimeSelected(object? sender, EventArgs e)
        {
            if (_updatingCombos) return;
            if (_cboTime.SelectedItem is not SlotChoice choice) return;

            if (choice.Selectable)
            {
                _lastValidTimeIndex = _cboTime.SelectedIndex;
                _lblError.Text = string.Empty;
                return;
            }

            _updatingCombos = true;
            try
            {
                _cboTime.SelectedIndex = _lastValidTimeIndex;
            }
            finally
            {
                _updatingCombos = false;
            }

            _lblError.Text = L.T("slots.selectFreeOnly");
        }

        /// <summary>Paints non-selectable slots in gray (booked / past / day off).</summary>
        private void OnTimeDrawItem(object? sender, DrawItemEventArgs e)
        {
            if (e.Index < 0 || e.Index >= _cboTime.Items.Count) return;

            e.DrawBackground();

            if (_cboTime.Items[e.Index] is SlotChoice choice)
            {
                bool selected = (e.State & DrawItemState.Selected) == DrawItemState.Selected;

                Color color = choice.Selectable
                    ? (selected ? SystemColors.HighlightText : UiStyle.TextPrimary)
                    : (selected ? SystemColors.GrayText : UiStyle.TextMuted);

                TextFormatFlags flags = TextFormatFlags.VerticalCenter |
                                        TextFormatFlags.EndEllipsis |
                                        (_cboTime.RightToLeft == RightToLeft.Yes
                                            ? TextFormatFlags.Right
                                            : TextFormatFlags.Left);

                TextRenderer.DrawText(
                    e.Graphics,
                    choice.ToString(),
                    e.Font ?? UiStyle.DefaultFont,
                    e.Bounds,
                    color,
                    flags);
            }

            e.DrawFocusRectangle();
        }

        private void UpdateSelectedPatientLabel()
        {
            if (_lblSelected == null) return;

            if (_selectedPatient == null)
            {
                _lblSelected.Text = L.T("appointments.noPatientSelected");
                _lblSelected.ForeColor = UiStyle.TextMuted;
                _lblSelected.BackColor = UiStyle.Background;
                return;
            }

            string phone = string.IsNullOrWhiteSpace(_selectedPatient.Phone)
                ? string.Empty
                : " - " + _selectedPatient.Phone;

            _lblSelected.Text = L.T("appointments.selectedPatient", _selectedPatient.FullName + phone);
            _lblSelected.ForeColor = UiStyle.Maroon;
            _lblSelected.BackColor = UiStyle.MaroonSoft;
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;

            _txtPatientSearch.Enabled = !busy;
            _lstPatients.Enabled = !busy;
            _cboDoctor.Enabled = !busy && _doctors.Count > 0;
            _dtpDate.Enabled = !busy;
            _cboTime.Enabled = !busy;
            _cboVisitType.Enabled = !busy;
            _txtExamType.Enabled = !busy;
            _txtNotes.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T(_isNew ? "appointments.add" : "appointments.edit");
            _lblTitle.Text = Text;

            _lblPatient.Text = L.T("appointments.patient");
            _lblDoctor.Text = L.T("appointments.doctor");
            _lblDate.Text = L.T("common.date");
            _lblTime.Text = L.T("appointments.time");
            _lblVisitType.Text = L.T("appointments.visitType");
            _lblExamType.Text = L.T("appointments.examType");
            _lblNotes.Text = L.T("appointments.notes");

            _txtPatientSearch.PlaceholderText = L.T("appointments.searchPlaceholder");
            _txtExamType.PlaceholderText = L.T("appointments.examTypePlaceholder");

            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in _fieldLabels)
                label.TextAlign = alignment;

            _lblSelected.TextAlign = alignment;
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            if (!_updatingCombos)
            {
                BuildDoctorItems();
                BuildVisitTypeItems();
                RefreshTimeItems();
            }

            UpdateSelectedPatientLabel();
            Localization.ApplyRtl(this);
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Next quarter-hour slot (08:00 … 21:45), tomorrow 09:00 at night.</summary>
        private static DateTime DefaultSlot()
        {
            DateTime moment = DateTime.Now.AddMinutes(AppointmentBLL.SlotMinutes);
            DateTime slot = new DateTime(
                moment.Year, moment.Month, moment.Day, moment.Hour,
                moment.Minute - moment.Minute % AppointmentBLL.SlotMinutes, 0);

            if (slot.TimeOfDay < new TimeSpan(8, 0, 0))
                slot = slot.Date.AddHours(8);

            if (slot.TimeOfDay > new TimeSpan(21, 45, 0))
                slot = slot.Date.AddDays(1).AddHours(9);

            return slot;
        }

        private static Appointment Copy(Appointment source)
        {
            return new Appointment
            {
                AppointmentID = source.AppointmentID,
                ClinicID = source.ClinicID,
                PatientID = source.PatientID,
                PatientName = source.PatientName,
                PatientPhone = source.PatientPhone,
                DoctorID = source.DoctorID,
                DoctorName = source.DoctorName,
                AppointmentDate = source.AppointmentDate,
                VisitType = source.VisitType,
                ExamType = source.ExamType,
                Status = source.Status,
                Notes = source.Notes
            };
        }

        private static Label CreateFieldLabel()
        {
            var label = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 6, 0)
            };
            UiStyle.StyleFieldLabel(label);
            label.AutoSize = false;
            label.Dock = DockStyle.Fill;
            label.Font = UiStyle.BoldFont;
            return label;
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
    }
}
