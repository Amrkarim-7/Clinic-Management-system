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
    /// Add / edit patient dialog.
    ///
    ///  - the age is recalculated as soon as the date of birth changes,
    ///  - the BMI is recalculated while the height / weight are typed,
    ///  - the allergy field is highlighted in red when it is not empty,
    ///  - the saved values are validated again by <see cref="PatientBLL"/>
    ///    (the dialog only reports localized errors, it never writes SQL).
    /// </summary>
    public sealed class PatientForm : Form
    {
        /// <summary>Localized entry of the gender combo box.</summary>
        private sealed class GenderOption
        {
            public string Value { get; init; } = "Male";
            public string Display { get; init; } = string.Empty;
            public override string ToString() => Display;
        }

        private readonly Patient _patient;
        private readonly bool _isNew;

        private readonly Label _lblTitle;
        private readonly Label _lblFullName;
        private readonly Label _lblDob;
        private readonly Label _lblGender;
        private readonly Label _lblPhone;
        private readonly Label _lblAddress;
        private readonly Label _lblHeight;
        private readonly Label _lblWeight;
        private readonly Label _lblBmi;
        private readonly Label _lblChronic;
        private readonly Label _lblAllergies;
        private readonly Label _lblNotes;
        private readonly Label _lblAgeValue;
        private readonly Label _lblBmiValue;
        private readonly Label _lblAllergyWarning;
        private readonly Label _lblError;

        private readonly PatientFilesPanel? _filesPanel;
        private readonly Button? _btnFilesToggle;
        private readonly TableLayoutPanel? _filesSection;
        private readonly Label? _lblFilesHint;

        private readonly TextBox _txtFullName;
        private readonly DateTimePicker _dtpDob;
        private readonly ComboBox _cboGender;
        private readonly TextBox _txtPhone;
        private readonly TextBox _txtAddress;
        private readonly TextBox _txtHeight;
        private readonly TextBox _txtWeight;
        private readonly TextBox _txtChronic;
        private readonly TextBox _txtAllergies;
        private readonly TextBox _txtNotes;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private readonly Label[] _fieldLabels;

        private bool _busy;

        /// <summary>True when the Doctor-only patient files section is expanded.</summary>
        private bool _filesExpanded = true;

        /// <summary>Guard against re-entering the phone sanitizer from TextChanged.</summary>
        private bool _sanitizingPhone;

        /// <summary>Creates the dialog. Pass null to register a new patient.</summary>
        public PatientForm(Patient? patient)
        {
            _isNew = patient == null || patient.PatientID <= 0;
            _patient = patient == null
                ? new Patient { Gender = "Male" }
                : new Patient
                {
                    PatientID = patient.PatientID,
                    ClinicID = patient.ClinicID,
                    FullName = patient.FullName,
                    DateOfBirth = patient.DateOfBirth,
                    Gender = patient.Gender,
                    Phone = patient.Phone,
                    Address = patient.Address,
                    HeightCm = patient.HeightCm,
                    WeightKg = patient.WeightKg,
                    ChronicDiseases = patient.ChronicDiseases,
                    Allergies = patient.Allergies,
                    Notes = patient.Notes,
                    CreatedDate = patient.CreatedDate,
                    IsDeleted = patient.IsDeleted
                };

            Text = L.T(_isNew ? "patients.add" : "patients.edit");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(800, 790);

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
                Text = L.T(_isNew ? "patients.add" : "patients.edit"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            // ---------------- Fields ----------------
            _lblFullName = CreateFieldLabel();
            _lblDob = CreateFieldLabel();
            _lblGender = CreateFieldLabel();
            _lblPhone = CreateFieldLabel();
            _lblAddress = CreateFieldLabel();
            _lblHeight = CreateFieldLabel();
            _lblWeight = CreateFieldLabel();
            _lblBmi = CreateFieldLabel();
            _lblChronic = CreateFieldLabel();
            _lblAllergies = CreateFieldLabel();
            _lblNotes = CreateFieldLabel();

            _fieldLabels = new[]
            {
                _lblFullName, _lblDob, _lblGender, _lblPhone, _lblAddress,
                _lblHeight, _lblWeight, _lblBmi, _lblChronic, _lblAllergies, _lblNotes
            };

            _txtFullName = new TextBox { Dock = DockStyle.Fill, MaxLength = PatientBLL.MaxNameLength };
            UiStyle.StyleTextBox(_txtFullName);

            _dtpDob = new DateTimePicker { Dock = DockStyle.Fill, Margin = new Padding(0) };
            UiStyle.StyleTextBox(_dtpDob);

            _lblAgeValue = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(10, 0, 0, 0)
            };

            var datePanel = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                Margin = new Padding(0),
                BackColor = Color.Transparent
            };
            datePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 180F));
            datePanel.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            datePanel.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            datePanel.Controls.Add(_dtpDob, 0, 0);
            datePanel.Controls.Add(_lblAgeValue, 1, 0);

            _cboGender = new ComboBox { Dock = DockStyle.Fill };
            UiStyle.StyleTextBox(_cboGender);

            // Phone: digits only, 11 characters maximum (the KeyPress / TextChanged
            // handlers below block extra typing and clean pasted text).
            _txtPhone = new TextBox { Dock = DockStyle.Fill, MaxLength = PatientBLL.MaxPhoneDigits };
            UiStyle.StyleTextBox(_txtPhone);

            _txtAddress = new TextBox { Dock = DockStyle.Fill, MaxLength = PatientBLL.MaxAddressLength };
            UiStyle.StyleTextBox(_txtAddress);

            _txtHeight = new TextBox { Dock = DockStyle.Fill, MaxLength = 8 };
            UiStyle.StyleTextBox(_txtHeight);

            _txtWeight = new TextBox { Dock = DockStyle.Fill, MaxLength = 8 };
            UiStyle.StyleTextBox(_txtWeight);

            _lblBmiValue = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _txtChronic = CreateMultilineBox();
            _txtAllergies = CreateMultilineBox();
            _txtNotes = CreateMultilineBox();

            // Allergy warning: red label shown when allergies are entered.
            _lblAllergyWarning = new Label
            {
                Text = L.T("patients.allergyAlert"),
                AutoSize = false,
                Dock = DockStyle.Fill,
                Visible = false,
                Margin = new Padding(0, 2, 0, 2)
            };
            UiStyle.StyleDangerLabel(_lblAllergyWarning);
            _lblAllergyWarning.AutoSize = false;
            _lblAllergyWarning.Dock = DockStyle.Fill;

            _lblError = new Label
            {
                Text = string.Empty,
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 2, 0, 0)
            };

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 120 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            // ================================================================
            //  Single flat body TableLayoutPanel (13 rows):
            //    8 × 38px  = Name, DOB, Gender, Phone, Address, Height, Weight, BMI
            //    64px      = Chronic diseases
            //    64px      = Allergies
            //    28px      = Allergy warning
            //    64px      = Notes
            //    34px      = Error
            // ================================================================
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                ColumnCount = 2,
                RowCount = 13,
                Margin = new Padding(0),
                Padding = new Padding(14, 10, 14, 10),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 165F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            // Eight single-line rows (38 px each)
            for (int r = 0; r < 8; r++)
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));

            // Chronic diseases
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
            // Allergies
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
            // Allergy warning label
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 28F));
            // Notes
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
            // Error label
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));

            // Row 0 — Full name
            body.Controls.Add(_lblFullName, 0, 0);
            body.Controls.Add(_txtFullName, 1, 0);
            // Row 1 — Date of birth + age
            body.Controls.Add(_lblDob, 0, 1);
            body.Controls.Add(datePanel, 1, 1);
            // Row 2 — Gender
            body.Controls.Add(_lblGender, 0, 2);
            body.Controls.Add(_cboGender, 1, 2);
            // Row 3 — Phone
            body.Controls.Add(_lblPhone, 0, 3);
            body.Controls.Add(_txtPhone, 1, 3);
            // Row 4 — Address
            body.Controls.Add(_lblAddress, 0, 4);
            body.Controls.Add(_txtAddress, 1, 4);
            // Row 5 — Height
            body.Controls.Add(_lblHeight, 0, 5);
            body.Controls.Add(_txtHeight, 1, 5);
            // Row 6 — Weight
            body.Controls.Add(_lblWeight, 0, 6);
            body.Controls.Add(_txtWeight, 1, 6);
            // Row 7 — BMI (read-only calculated value)
            body.Controls.Add(_lblBmi, 0, 7);
            body.Controls.Add(_lblBmiValue, 1, 7);
            // Row 8 — Chronic diseases
            body.Controls.Add(_lblChronic, 0, 8);
            body.Controls.Add(_txtChronic, 1, 8);
            // Row 9 — Allergies
            body.Controls.Add(_lblAllergies, 0, 9);
            body.Controls.Add(_txtAllergies, 1, 9);
            // Row 10 — Allergy warning (spans both columns)
            body.Controls.Add(_lblAllergyWarning, 0, 10);
            body.SetColumnSpan(_lblAllergyWarning, 2);
            // Row 11 — Notes
            body.Controls.Add(_lblNotes, 0, 11);
            body.Controls.Add(_txtNotes, 1, 11);
            // Row 12 — Error (spans both columns)
            body.Controls.Add(_lblError, 0, 12);
            body.SetColumnSpan(_lblError, 2);

            // Calculate body height from row heights
            body.Height = 8 * 38 + 64 + 64 + 28 + 64 + 34 + body.Padding.Vertical;
            // = 304 + 190 + 20 (padding) = 582 + 2*10 = 582 (using 20 vertical padding)

            // ================================================================
            //  Patient files section (Doctor only, collapsible)
            // ================================================================
            if (PermissionService.CurrentUserCan(Permission.PatientFilesView))
            {
                _btnFilesToggle = new Button
                {
                    Dock = DockStyle.Fill,
                    FlatStyle = FlatStyle.Flat,
                    BackColor = UiStyle.MaroonSoft,
                    ForeColor = UiStyle.Maroon,
                    Font = UiStyle.BoldFont,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Cursor = Cursors.Hand,
                    Margin = new Padding(0),
                    Padding = new Padding(10, 0, 10, 0),
                    UseVisualStyleBackColor = false
                };
                _btnFilesToggle.FlatAppearance.BorderSize = 0;
                _btnFilesToggle.Click += OnFilesToggleClick;

                _lblFilesHint = new Label
                {
                    AutoSize = false,
                    Dock = DockStyle.Fill,
                    Font = UiStyle.SmallFont,
                    ForeColor = UiStyle.TextMuted,
                    TextAlign = ContentAlignment.MiddleLeft,
                    Margin = new Padding(0),
                    Padding = new Padding(10, 0, 10, 0)
                };

                _filesPanel = new PatientFilesPanel { Dock = DockStyle.Fill, Margin = new Padding(0) };

                var filesContent = new TableLayoutPanel
                {
                    Dock = DockStyle.Fill,
                    ColumnCount = 1,
                    RowCount = 2,
                    Margin = new Padding(0),
                    BackColor = UiStyle.White
                };
                filesContent.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                filesContent.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));
                filesContent.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
                filesContent.Controls.Add(_lblFilesHint, 0, 0);
                filesContent.Controls.Add(_filesPanel, 0, 1);

                _filesSection = new TableLayoutPanel
                {
                    Dock = DockStyle.Top,
                    ColumnCount = 1,
                    RowCount = 2,
                    Height = 40 + 250,
                    Margin = new Padding(0),
                    BackColor = UiStyle.White
                };
                _filesSection.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
                _filesSection.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));
                _filesSection.RowStyles.Add(new RowStyle(SizeType.Absolute, 250F));
                _filesSection.Controls.Add(_btnFilesToggle, 0, 0);
                _filesSection.Controls.Add(filesContent, 0, 1);
            }

            // ================================================================
            //  Scroll panel stacking body + optional files section
            // ================================================================
            var scroll = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = UiStyle.White,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            var stack = new TableLayoutPanel
            {
                Dock = DockStyle.Top,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = _filesSection == null ? 1 : 2,
                Margin = new Padding(0),
                Padding = new Padding(0),
                BackColor = UiStyle.White
            };
            stack.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            if (_filesSection != null)
                stack.RowStyles.Add(new RowStyle(SizeType.AutoSize));

            stack.Controls.Add(body, 0, 0);
            if (_filesSection != null)
                stack.Controls.Add(_filesSection, 0, 1);

            scroll.Controls.Add(stack);

            Controls.Add(scroll);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // ---------------- Initial values ----------------
            _txtFullName.Text = _patient.FullName;
            _txtPhone.Text = _patient.Phone ?? string.Empty;
            _txtAddress.Text = _patient.Address ?? string.Empty;
            _txtHeight.Text = _patient.HeightCm.HasValue
                ? _patient.HeightCm.Value.ToString("0.#", CultureInfo.InvariantCulture)
                : string.Empty;
            _txtWeight.Text = _patient.WeightKg.HasValue
                ? _patient.WeightKg.Value.ToString("0.#", CultureInfo.InvariantCulture)
                : string.Empty;
            _txtChronic.Text = _patient.ChronicDiseases ?? string.Empty;
            _txtAllergies.Text = _patient.Allergies ?? string.Empty;
            _txtNotes.Text = _patient.Notes ?? string.Empty;

            if (_filesPanel != null)
            {
                if (_isNew)
                {
                    _filesPanel.BeginPendingMode(_txtFullName.Text);
                    _txtFullName.TextChanged += (_, _) => _filesPanel.SetPendingPatientName(_txtFullName.Text);
                }
                else
                {
                    _filesPanel.SetPatient(_patient);
                }
            }

            // DateTimePicker rejects values outside MinDate / MaxDate, so clamp first.
            _dtpDob.MinDate = DateTime.Today.AddYears(-PatientBLL.MaxAgeYears);
            _dtpDob.MaxDate = DateTime.Today;

            DateTime initialDate = _isNew ? DateTime.Today.AddYears(-30) : _patient.DateOfBirth.Date;
            if (initialDate < _dtpDob.MinDate) initialDate = _dtpDob.MinDate;
            if (initialDate > _dtpDob.MaxDate) initialDate = _dtpDob.MaxDate;
            _dtpDob.Value = initialDate;

            // ---------------- Events ----------------
            _dtpDob.ValueChanged += (_, _) => UpdateAgeLabel();
            _txtHeight.TextChanged += (_, _) => UpdateBmiLabel();
            _txtWeight.TextChanged += (_, _) => UpdateBmiLabel();
            _txtAllergies.TextChanged += OnAllergiesTextChanged;
            _txtPhone.KeyPress += OnPhoneKeyPress;
            _txtPhone.TextChanged += OnPhoneTextChanged;

            ApplyLanguage();
            UpdateAgeLabel();
            UpdateBmiLabel();
            OnAllergiesTextChanged(_txtAllergies, EventArgs.Empty);
        }

        /// <summary>The patient after a successful save (new PatientID for a new record).</summary>
        public Patient SavedPatient => _patient;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            _txtFullName.Focus();
        }

        // ------------------------------------------------------------------
        //  Live calculations
        // ------------------------------------------------------------------
        private void UpdateAgeLabel()
        {
            int age = PatientBLL.CalculateAge(_dtpDob.Value.Date);
            _lblAgeValue.Text = L.T("patients.ageYears", age);
        }

        private void UpdateBmiLabel()
        {
            decimal? bmi = PatientBLL.CalculateBmi(ReadMeasure(_txtHeight.Text), ReadMeasure(_txtWeight.Text));
            _lblBmiValue.Text = bmi.HasValue
                ? bmi.Value.ToString("0.0", Localization.FormatCulture)
                : L.T("patients.bmiNone");
        }

        /// <summary>Shows the red allergy warning and tints the field when allergies are entered.</summary>
        private void OnAllergiesTextChanged(object? sender, EventArgs e)
        {
            bool hasAllergies = !string.IsNullOrWhiteSpace(_txtAllergies.Text);
            _lblAllergyWarning.Visible = hasAllergies;
            _txtAllergies.BackColor = hasAllergies ? UiStyle.DangerLight : UiStyle.White;
        }

        /// <summary>Collapses / expands the Doctor-only patient files section.</summary>
        private void OnFilesToggleClick(object? sender, EventArgs e)
        {
            _filesExpanded = !_filesExpanded;

            if (_filesSection != null)
            {
                _filesSection.RowStyles[1].Height = _filesExpanded ? 250F : 0F;
                _filesSection.Height = _filesExpanded ? 290 : 40;

                if (_filesSection.GetControlFromPosition(0, 1) is Control content)
                    content.Visible = _filesExpanded;
            }

            UpdateFilesSectionText();
        }

        /// <summary>Applies the localized "Patient files" header and the arrow.</summary>
        private void UpdateFilesSectionText()
        {
            if (_btnFilesToggle == null) return;

            string arrow = _filesExpanded ? "▼ " : "▶ ";
            _btnFilesToggle.Text = arrow + L.T("patients.filesSection");

            _btnFilesToggle.TextAlign = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            if (_lblFilesHint != null)
            {
                _lblFilesHint.Text = _isNew
                    ? L.T("patients.filesNewHint")
                    : L.T("files.uploadHint", _patient.FullName);

                _lblFilesHint.TextAlign = L.IsRtl
                    ? ContentAlignment.MiddleRight
                    : ContentAlignment.MiddleLeft;
            }
        }

        // ------------------------------------------------------------------
        //  Phone input guard (digits only, 11 digits maximum)
        // ------------------------------------------------------------------
        /// <summary>
        /// Blocks every non-digit key and every digit beyond the 11th while the
        /// user types. Control keys (Backspace, Delete, arrows, Ctrl+V...) are
        /// left untouched so pasting still works (the pasted text is then cleaned
        /// by <see cref="OnPhoneTextChanged"/>).
        /// </summary>
        private void OnPhoneKeyPress(object? sender, KeyPressEventArgs e)
        {
            if (char.IsControl(e.KeyChar)) return;

            if (!char.IsDigit(e.KeyChar))
            {
                e.Handled = true;
                return;
            }

            // A selected block is replaced by the new digit, so it is always allowed.
            bool full = _txtPhone.TextLength >= PatientBLL.MaxPhoneDigits;
            if (full && _txtPhone.SelectionLength == 0)
                e.Handled = true;
        }

        /// <summary>
        /// Keeps the phone box as digits only (this also covers pasted text, which
        /// bypasses KeyPress) and trims it to 11 characters. The BLL still
        /// validates the Egyptian mobile format (01xxxxxxxxx) on save.
        /// </summary>
        private void OnPhoneTextChanged(object? sender, EventArgs e)
        {
            if (_sanitizingPhone) return;

            string current = _txtPhone.Text;
            var builder = new System.Text.StringBuilder(PatientBLL.MaxPhoneDigits);

            foreach (char character in current)
            {
                if (builder.Length >= PatientBLL.MaxPhoneDigits) break;
                if (char.IsDigit(character)) builder.Append(character);
            }

            string sanitized = builder.ToString();
            if (string.Equals(sanitized, current, StringComparison.Ordinal)) return;

            _sanitizingPhone = true;
            try
            {
                int caret = Math.Min(_txtPhone.SelectionStart, sanitized.Length);
                _txtPhone.Text = sanitized;
                _txtPhone.SelectionStart = caret;
            }
            finally
            {
                _sanitizingPhone = false;
            }
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            decimal? height;
            decimal? weight;

            if (!TryReadMeasure(_txtHeight, out height))
            {
                _lblError.Text = L.T("validation.invalidNumber");
                _txtHeight.Focus();
                return;
            }

            if (!TryReadMeasure(_txtWeight, out weight))
            {
                _lblError.Text = L.T("validation.invalidNumber");
                _txtWeight.Focus();
                return;
            }

            Patient patient = BuildPatient(height, weight);

            // Same validation as the BLL, shown inline before touching the database.
            ServiceResult validation = PatientBLL.Validate(patient);
            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                return;
            }

            // Duplicate phone: warn (business rule), but allow saving after confirmation.
            if (!string.IsNullOrWhiteSpace(patient.Phone))
            {
                ServiceResult<List<Patient>> duplicates = await PatientBLL.FindByPhoneAsync(
                    patient.Phone,
                    _isNew ? null : patient.PatientID);

                if (duplicates.Success && duplicates.Data != null && duplicates.Data.Count > 0)
                {
                    var names = new List<string>();
                    foreach (Patient duplicate in duplicates.Data)
                        names.Add(duplicate.FullName);

                    if (!Confirm(L.T("patients.duplicatePhoneConfirm", string.Join(", ", names))))
                        return;
                }
            }

            SetBusy(true);
            try
            {
                ServiceResult result;

                if (_isNew)
                {
                    ServiceResult<Patient> created = await PatientBLL.CreateAsync(patient);
                    result = created;
                    if (created.Success && created.Data != null)
                    {
                        CopyPatient(created.Data, _patient);

                        // Files chosen before the patient existed are now uploaded
                        // (the patient row exists and its PatientID is known).
                        if (_filesPanel != null && _filesPanel.HasPendingFiles)
                        {
                            ServiceResult filesResult = await _filesPanel.SavePendingAsync(_patient.PatientID);
                            if (!filesResult.Success)
                                ShowFilesWarning(filesResult.Message);
                        }
                    }
                }
                else
                {
                    result = await PatientBLL.UpdateAsync(patient);
                    if (result.Success)
                        CopyPatient(patient, _patient);
                }

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the patient failed unexpectedly.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Reads the controls into a Patient object (no SQL here).</summary>
        private Patient BuildPatient(decimal? height, decimal? weight)
        {
            return new Patient
            {
                PatientID = _patient.PatientID,
                ClinicID = _patient.ClinicID,
                FullName = _txtFullName.Text,
                DateOfBirth = _dtpDob.Value.Date,
                Gender = SelectedGender(),
                Phone = _txtPhone.Text,
                Address = _txtAddress.Text,
                HeightCm = height,
                WeightKg = weight,
                ChronicDiseases = _txtChronic.Text,
                Allergies = _txtAllergies.Text,
                Notes = _txtNotes.Text,
                CreatedDate = _patient.CreatedDate,
                IsDeleted = _patient.IsDeleted
            };
        }

        private static void CopyPatient(Patient source, Patient target)
        {
            target.PatientID = source.PatientID;
            target.ClinicID = source.ClinicID;
            target.FullName = source.FullName;
            target.DateOfBirth = source.DateOfBirth;
            target.Gender = source.Gender;
            target.Phone = source.Phone;
            target.Address = source.Address;
            target.HeightCm = source.HeightCm;
            target.WeightKg = source.WeightKg;
            target.ChronicDiseases = source.ChronicDiseases;
            target.Allergies = source.Allergies;
            target.Notes = source.Notes;
            target.CreatedDate = source.CreatedDate;
            target.IsDeleted = source.IsDeleted;
        }

        private string SelectedGender()
        {
            return _cboGender.SelectedItem is GenderOption option ? option.Value : string.Empty;
        }

        /// <summary>Reads "175" / "175.5" / "175,5" into a decimal (empty = null).</summary>
        private static decimal? ReadMeasure(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return null;

            string normalized = text.Trim()
                .Replace(',', '.')
                .Replace('\u066B', '.')    // Arabic decimal separator
                .Replace("\u066C", string.Empty); // Arabic thousands separator

            return decimal.TryParse(
                normalized,
                NumberStyles.Number,
                CultureInfo.InvariantCulture,
                out decimal value)
                ? value
                : null;
        }

        private static bool TryReadMeasure(TextBox box, out decimal? value)
        {
            value = null;

            if (string.IsNullOrWhiteSpace(box.Text))
                return true;

            string normalized = box.Text.Trim()
                .Replace(',', '.')
                .Replace('\u066B', '.')
                .Replace("\u066C", string.Empty);

            if (!decimal.TryParse(normalized, NumberStyles.Number, CultureInfo.InvariantCulture, out decimal parsed))
                return false;

            value = parsed;
            return true;
        }

        private bool Confirm(string message)
        {
            MessageBoxOptions options = L.IsRtl
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;

            return MessageBox.Show(this, message, L.T("common.confirm"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, options) == DialogResult.Yes;
        }

        /// <summary>
        /// The patient was saved but at least one of the selected files could not
        /// be stored. The dialog still closes (the patient exists); the warning
        /// names the problem so the Doctor can add the file from the profile.
        /// </summary>
        private void ShowFilesWarning(string message)
        {
            MessageBoxOptions options = L.IsRtl
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;

            MessageBox.Show(this, message, L.T("common.warning"), MessageBoxButtons.OK,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, options);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;

            _txtFullName.Enabled = !busy;
            _dtpDob.Enabled = !busy;
            _cboGender.Enabled = !busy;
            _txtPhone.Enabled = !busy;
            _txtAddress.Enabled = !busy;
            _txtHeight.Enabled = !busy;
            _txtWeight.Enabled = !busy;
            _txtChronic.Enabled = !busy;
            _txtAllergies.Enabled = !busy;
            _txtNotes.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            if (_btnFilesToggle != null) _btnFilesToggle.Enabled = !busy;
            if (_filesPanel != null) _filesPanel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T(_isNew ? "patients.add" : "patients.edit");
            _lblTitle.Text = Text;

            _lblFullName.Text = L.T("patients.fullName");
            _lblDob.Text = L.T("patients.dateOfBirth");
            _lblGender.Text = L.T("patients.gender");
            _lblPhone.Text = L.T("patients.phone");
            _lblAddress.Text = L.T("patients.address");
            _lblHeight.Text = L.T("patients.height");
            _lblWeight.Text = L.T("patients.weight");
            _lblBmi.Text = L.T("patients.bmi");
            _lblChronic.Text = L.T("patients.chronicDiseases");
            _lblAllergies.Text = L.T("patients.allergies");
            _lblNotes.Text = L.T("patients.notes");

            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            _lblAllergyWarning.Text = L.T("patients.allergyAlert");

            ContentAlignment labelAlignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in _fieldLabels)
            {
                label.TextAlign = labelAlignment;
                label.Padding = L.IsRtl ? new Padding(0, 0, 6, 0) : new Padding(0, 0, 6, 0);
            }

            _lblAgeValue.TextAlign = labelAlignment;
            _lblBmiValue.TextAlign = labelAlignment;
            _lblAllergyWarning.TextAlign = labelAlignment;
            _lblError.TextAlign = labelAlignment;

            BuildGenderItems();
            UpdateAgeLabel();
            UpdateBmiLabel();
            UpdateFilesSectionText();

            Localization.ApplyRtl(this);
        }

        /// <summary>Rebuilds the gender entries so their texts follow the language.</summary>
        private void BuildGenderItems()
        {
            if (_cboGender == null) return;

            string selected = SelectedGender();
            if (string.IsNullOrEmpty(selected) && !string.IsNullOrEmpty(_patient.Gender))
                selected = _patient.Gender;

            _cboGender.Items.Clear();
            _cboGender.Items.Add(new GenderOption { Value = "Male", Display = L.T("common.male") });
            _cboGender.Items.Add(new GenderOption { Value = "Female", Display = L.T("common.female") });

            int index = string.Equals(selected, "Female", StringComparison.OrdinalIgnoreCase) ? 1 : 0;
            _cboGender.SelectedIndex = index;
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

        private static TextBox CreateMultilineBox()
        {
            var box = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                AcceptsReturn = true
            };
            UiStyle.StyleTextBox(box);
            return box;
        }
    }
}
