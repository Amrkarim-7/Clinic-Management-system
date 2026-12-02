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
    /// "Add / edit medicine" dialog of the prescription screen.
    ///
    ///  - the medicine name is an AUTOCOMPLETE box filled from the global
    ///    dbo.EgyptianMedicines catalogue (English + Arabic trade names, active
    ///    ingredient and form are shown),
    ///  - a name that is not in the catalogue is accepted as free text,
    ///  - ALLERGY ALERT: before the medicine is accepted, its name and active
    ///    ingredient are compared with the patient's allergies. A match shows a
    ///    blocking warning; the doctor must confirm, and the confirmation is
    ///    written to AuditLog.
    /// </summary>
    public sealed class PrescriptionItemForm : Form
    {
        /// <summary>Entry of the medicine autocomplete list.</summary>
        private sealed class MedicineChoice
        {
            public Medicine Medicine { get; init; } = new Medicine();
            public string Display { get; init; } = string.Empty;

            public override string ToString() => Display;
        }

        private readonly Patient _patient;
        private readonly PrescriptionItem? _existing;
        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblPatient;
        private readonly Label _lblAllergies;
        private readonly Label _lblMedicine;
        private readonly Label _lblIngredientCaption;
        private readonly Label _lblFormCaption;
        private readonly Label _lblStrengthCaption;
        private readonly Label _lblIngredient;
        private readonly Label _lblForm;
        private readonly Label _lblStrength;
        private readonly Label _lblDose;
        private readonly Label _lblFrequency;
        private readonly Label _lblDuration;
        private readonly Label _lblInstructions;
        private readonly Label _lblHint;
        private readonly Label _lblError;

        private readonly ComboBox _cboMedicine;
        private readonly TextBox _txtDose;
        private readonly TextBox _txtFrequency;
        private readonly TextBox _txtDuration;
        private readonly TextBox _txtInstructions;

        private readonly Button _btnSave;
        private readonly Button _btnCancel;
        private readonly Button _btnSaveMedicine;

        private readonly List<Medicine> _catalogue = new List<Medicine>();

        private bool _busy;
        private bool _updatingMedicine;

        /// <summary>Guards the async "is this medicine in the dictionary?" lookup
        /// against stale answers (fast typing).</summary>
        private int _lookupVersion;

        public PrescriptionItemForm(Patient patient, PrescriptionItem? existing = null)
        {
            _patient = patient ?? throw new ArgumentNullException(nameof(patient));
            _existing = existing;

            Text = L.T(existing == null ? "prescriptions.addItemTitle" : "prescriptions.editItemTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(760, 600);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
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
            _lblPatient = CreateFieldLabel(UiStyle.BoldFont);
            _lblAllergies = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Danger,
                BackColor = UiStyle.DangerLight,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 0, 0, 6)
            };

            _lblMedicine = CreateFieldLabel(UiStyle.BoldFont);
            _lblIngredientCaption = CreateFieldLabel(UiStyle.SmallFont);
            _lblFormCaption = CreateFieldLabel(UiStyle.SmallFont);
            _lblStrengthCaption = CreateFieldLabel(UiStyle.SmallFont);
            _lblDose = CreateFieldLabel(UiStyle.BoldFont);
            _lblFrequency = CreateFieldLabel(UiStyle.BoldFont);
            _lblDuration = CreateFieldLabel(UiStyle.BoldFont);
            _lblInstructions = CreateFieldLabel(UiStyle.BoldFont);

            _lblIngredient = CreateValueLabel();
            _lblForm = CreateValueLabel();
            _lblStrength = CreateValueLabel();

            _lblHint = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                MaximumSize = new Size(660, 0),
                Margin = new Padding(0, 4, 0, 0)
            };

            _lblError = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            // ---------------- Inputs ----------------
            _cboMedicine = new ComboBox
            {
                Dock = DockStyle.Fill,
                DropDownStyle = ComboBoxStyle.DropDown,
                AutoCompleteMode = AutoCompleteMode.SuggestAppend,
                AutoCompleteSource = AutoCompleteSource.CustomSource,
                Font = UiStyle.DefaultFont,
                BackColor = UiStyle.White,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 4, 0, 4)
            };
            _cboMedicine.SelectedIndexChanged += OnMedicineSelected;
            _cboMedicine.TextChanged += OnMedicineTextChanged;

            _txtDose = CreateInput();
            _txtFrequency = CreateInput();
            _txtDuration = CreateInput();
            _txtInstructions = CreateInput();

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 140 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            // Shown only when the typed medicine is NOT in the dictionary and the
            // user may maintain the catalogue (Doctor). It opens a small dialog and
            // never closes this one, so the dose / frequency / duration are kept.
            _btnSaveMedicine = new RoundedButton
            {
                Text = L.T("prescriptions.saveMedicine"),
                Width = 220,
                Height = 28,
                Visible = false,
                Margin = new Padding(0, 1, 0, 1)
            };
            UiStyle.StyleSecondaryButton(_btnSaveMedicine);
            _btnSaveMedicine.Click += OnSaveMedicineClick;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            // ---------------- Layout ----------------
            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 14,
                Padding = new Padding(24, 12, 24, 12),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 170F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            int[] rowHeights = { 32, 34, 42, 34, 34, 34, 40, 40, 40, 40, 30, 30, 40, 30 };
            foreach (int height in rowHeights)
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, height));

            body.Controls.Add(_lblPatient, 0, 0);
            body.SetColumnSpan(_lblPatient, 2);

            body.Controls.Add(_lblAllergies, 0, 1);
            body.SetColumnSpan(_lblAllergies, 2);

            body.Controls.Add(_lblMedicine, 0, 2);
            body.Controls.Add(_cboMedicine, 1, 2);

            body.Controls.Add(_lblIngredientCaption, 0, 3);
            body.Controls.Add(_lblIngredient, 1, 3);

            body.Controls.Add(_lblFormCaption, 0, 4);
            body.Controls.Add(_lblForm, 1, 4);

            body.Controls.Add(_lblStrengthCaption, 0, 5);
            body.Controls.Add(_lblStrength, 1, 5);

            body.Controls.Add(_lblDose, 0, 6);
            body.Controls.Add(_txtDose, 1, 6);

            body.Controls.Add(_lblFrequency, 0, 7);
            body.Controls.Add(_txtFrequency, 1, 7);

            body.Controls.Add(_lblDuration, 0, 8);
            body.Controls.Add(_txtDuration, 1, 8);

            body.Controls.Add(_lblInstructions, 0, 9);
            body.Controls.Add(_txtInstructions, 1, 9);

            body.Controls.Add(_lblHint, 0, 10);
            body.SetColumnSpan(_lblHint, 2);

            // Row 11 was reserved for the "Save Medicine" action.
            body.Controls.Add(_btnSaveMedicine, 0, 11);
            body.SetColumnSpan(_btnSaveMedicine, 2);

            body.Controls.Add(_lblError, 0, 12);
            body.SetColumnSpan(_lblError, 2);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // Existing item: show its values, the medicine text is kept as typed.
            if (_existing != null)
            {
                _cboMedicine.Text = _existing.MedicineName;
                _txtDose.Text = _existing.Dose ?? string.Empty;
                _txtFrequency.Text = _existing.Frequency ?? string.Empty;
                _txtDuration.Text = _existing.Duration ?? string.Empty;
                _txtInstructions.Text = _existing.Instructions ?? string.Empty;
            }

            ApplyLanguage();
            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>The medicine after a successful save (null until then).</summary>
        public PrescriptionItem? Item { get; private set; }

        /// <summary>True when the doctor confirmed an allergy warning for this medicine.</summary>
        public bool AllergyConfirmed { get; private set; }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            Localization.ApplyRtl(this);

            await RunSafeAsync(LoadCatalogueAsync);

            if (_existing == null)
                _cboMedicine.Focus();
            else
                _txtDose.Focus();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _languageSubscribed)
                Localization.LanguageChanged -= OnLanguageChanged;

            base.Dispose(disposing);
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* the dialog is closing */ }
                return;
            }

            ApplyLanguage();
            Localization.ApplyRtl(this);
            RefreshCatalogueItems();
        }

        // ------------------------------------------------------------------
        //  Catalogue / autocomplete
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadCatalogueAsync()
        {
            ServiceResult<List<Medicine>> result = await MedicineBLL.SearchAsync(null, MedicineBLL.AutocompleteTake);

            if (!result.Success)
            {
                _lblError.Text = result.Message;
                return;
            }

            _catalogue.Clear();
            if (result.Data != null)
                _catalogue.AddRange(result.Data);

            RefreshCatalogueItems();
        }

        /// <summary>
        /// Fills the autocomplete box with the catalogue labels ("Panadol
        /// (Paracetamol) 500 mg - Tablet") and rebuilds the native autocomplete
        /// source from the same labels.
        /// </summary>
        private void RefreshCatalogueItems()
        {
            string text = _cboMedicine.Text;

            _updatingMedicine = true;
            try
            {
                _cboMedicine.BeginUpdate();
                _cboMedicine.Items.Clear();

                var source = new AutoCompleteStringCollection();

                foreach (Medicine medicine in _catalogue)
                {
                    string display = BuildDisplay(medicine);
                    _cboMedicine.Items.Add(new MedicineChoice { Medicine = medicine, Display = display });
                    source.Add(display);
                }

                _cboMedicine.AutoCompleteCustomSource = source;
                _cboMedicine.EndUpdate();

                _cboMedicine.Text = text;
            }
            finally
            {
                _updatingMedicine = false;
            }
        }

        /// <summary>Label of one medicine: active ingredient and form are visible.</summary>
        private static string BuildDisplay(Medicine medicine)
        {
            string name = medicine.DisplayName(L.CurrentLanguage);

            if (string.IsNullOrWhiteSpace(name))
                name = medicine.TradeNameEn;

            var parts = new List<string>();

            if (!string.IsNullOrWhiteSpace(medicine.ActiveIngredient))
                parts.Add(medicine.ActiveIngredient!);

            if (!string.IsNullOrWhiteSpace(medicine.Strength))
                parts.Add(medicine.Strength!);

            if (!string.IsNullOrWhiteSpace(medicine.Form))
                parts.Add(medicine.Form!);

            return parts.Count == 0 ? name : name + " (" + string.Join(", ", parts) + ")";
        }

        private void OnMedicineSelected(object? sender, EventArgs e)
        {
            if (_updatingMedicine) return;
            if (_cboMedicine.SelectedItem is not MedicineChoice choice) return;

            // An entry of the dictionary: there is nothing to save.
            _lookupVersion++;
            ShowSaveMedicineButton(false);

            _lblIngredient.Text = ValueOrNone(choice.Medicine.ActiveIngredient);
            _lblForm.Text = ValueOrNone(choice.Medicine.Form);
            _lblStrength.Text = ValueOrNone(choice.Medicine.Strength);
            _lblError.Text = string.Empty;
            _lblHint.Text = L.T("prescriptions.freeTextHint");
        }

        private async void OnMedicineTextChanged(object? sender, EventArgs e)
        {
            if (_updatingMedicine) return;

            string text = _cboMedicine.Text.Trim();
            int version = ++_lookupVersion;

            if (text.Length == 0 || _cboMedicine.SelectedItem is MedicineChoice)
            {
                if (text.Length == 0)
                {
                    _lblIngredient.Text = L.T("common.none");
                    _lblForm.Text = L.T("common.none");
                    _lblStrength.Text = L.T("common.none");
                    ShowSaveMedicineButton(false);
                }
                return;
            }

            // Free text: resolve the catalogue entry to show its details (without
            // changing what the doctor typed).
            ServiceResult<List<Medicine>> result = await MedicineBLL.SearchAsync(text, 1);

            // A newer keystroke already started another lookup (or the dialog closed).
            if (version != _lookupVersion || IsDisposed || Disposing) return;

            Medicine? match = result.Success && result.Data != null && result.Data.Count > 0
                ? result.Data[0]
                : null;

            bool exact = match != null &&
                         (string.Equals(match.TradeNameEn, text, StringComparison.OrdinalIgnoreCase) ||
                          string.Equals(match.TradeNameAr, text, StringComparison.OrdinalIgnoreCase));

            _lblIngredient.Text = exact ? ValueOrNone(match!.ActiveIngredient) : L.T("common.none");
            _lblForm.Text = exact ? ValueOrNone(match!.Form) : L.T("common.none");
            _lblStrength.Text = exact ? ValueOrNone(match!.Strength) : L.T("common.none");
            _lblHint.Text = exact ? L.T("prescriptions.freeTextHint") : L.T("prescriptions.saveMedicineHint");

            // Not in dbo.EgyptianMedicines: offer to add it to the dictionary.
            ShowSaveMedicineButton(!exact);
        }

        /// <summary>
        /// Shows the "Save Medicine" button only for a medicine that is not in the
        /// dictionary and only when the user may write to the dictionary (Doctor).
        /// </summary>
        private void ShowSaveMedicineButton(bool visible)
        {
            bool allowed = PermissionService.CurrentUserCan(Permission.MedicinesManage);
            _btnSaveMedicine.Visible = visible && allowed;
        }

        // ------------------------------------------------------------------
        //  Save the missing medicine to the dictionary
        // ------------------------------------------------------------------
        private void OnSaveMedicineClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            if (!PermissionService.CurrentUserCan(Permission.MedicinesManage))
            {
                _lblError.Text = L.T("msg.noPermission");
                return;
            }

            string typedName = _cboMedicine.Text.Trim();
            if (typedName.Length == 0)
            {
                _lblError.Text = L.T("prescriptions.validation.medicineRequired");
                _cboMedicine.Focus();
                return;
            }

            // The nested dialog only collects the values; the BLL applies the
            // duplicate-name rule, the max lengths and the audit entry.
            using var form = new SaveMedicineForm(typedName);

            // The item dialog stays open, so every entered value is preserved.
            if (form.ShowDialog(this) != DialogResult.OK || form.SavedMedicine == null)
                return;

            Medicine saved = form.SavedMedicine;

            // Add the new entry to the in-memory catalogue, then rebuild the
            // autocomplete so the medicine is immediately selectable.
            int index = _catalogue.FindIndex(m => m.MedicineID == saved.MedicineID);
            if (index >= 0)
                _catalogue[index] = saved;
            else
                _catalogue.Add(saved);

            _updatingMedicine = true;
            try
            {
                RefreshCatalogueItems();

                _cboMedicine.Text = saved.TradeNameEn;
                _lblIngredient.Text = ValueOrNone(saved.ActiveIngredient);
                _lblForm.Text = ValueOrNone(saved.Form);
                _lblStrength.Text = ValueOrNone(saved.Strength);
            }
            finally
            {
                _updatingMedicine = false;
            }

            _lookupVersion++;          // cancel any lookup started before the save
            ShowSaveMedicineButton(false);

            _lblError.Text = string.Empty;
            _lblHint.Text = L.T("prescriptions.medicineSaved");
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            string medicineName = _cboMedicine.Text.Trim();

            if (medicineName.Length == 0)
            {
                _lblError.Text = L.T("prescriptions.validation.medicineRequired");
                return;
            }

            if (medicineName.Length > PrescriptionBLL.MaxMedicineNameLength)
            {
                _lblError.Text = L.T("validation.maxLength", PrescriptionBLL.MaxMedicineNameLength);
                return;
            }

            string? ingredient = _cboMedicine.SelectedItem is MedicineChoice choice
                ? choice.Medicine.ActiveIngredient
                : null;

            SetBusy(true);
            try
            {
                // ---- ALLERGY ALERT (blocking warning) ----
                List<string> matches = await PrescriptionBLL.CheckAllergyAsync(_patient, medicineName, ingredient);

                if (matches.Count > 0)
                {
                    bool confirmed = ConfirmAllergy(matches, medicineName);

                    if (!confirmed)
                    {
                        _lblError.Text = L.T("prescriptions.allergyBlocked");
                        return;
                    }

                    AllergyConfirmed = true;
                    await PrescriptionBLL.LogAllergyOverrideAsync(_patient, medicineName, matches);
                }

                Item = new PrescriptionItem
                {
                    MedicineName = medicineName,
                    Dose = NullIfEmpty(_txtDose.Text),
                    Frequency = NullIfEmpty(_txtFrequency.Text),
                    Duration = NullIfEmpty(_txtDuration.Text),
                    Instructions = NullIfEmpty(_txtInstructions.Text),
                    AllergyConfirmed = AllergyConfirmed,
                    AllergyMatches = matches
                };

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the prescription item failed.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Blocking allergy confirmation (No = the medicine is not added).</summary>
        private bool ConfirmAllergy(IReadOnlyList<string> matches, string medicineName)
        {
            string message = L.T(
                "prescriptions.allergyWarning",
                string.Join(", ", matches),
                medicineName);

            MessageBoxOptions options = L.IsRtl
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;

            return MessageBox.Show(
                this,
                message,
                L.T("prescriptions.allergyWarningTitle"),
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning,
                MessageBoxDefaultButton.Button2,
                options) == DialogResult.Yes;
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
                Logger.Error("Prescription item dialog operation failed.", ex);
                _lblError.Text = L.T("msg.error");
            }
            finally
            {
                SetBusy(false);
            }
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            _cboMedicine.Enabled = !busy;
            _txtDose.Enabled = !busy;
            _txtFrequency.Enabled = !busy;
            _txtDuration.Enabled = !busy;
            _txtInstructions.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;
            _btnSaveMedicine.Enabled = !busy;
            UseWaitCursor = busy;
        }

        // ------------------------------------------------------------------
        //  Localization / factories
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T(_existing == null ? "prescriptions.addItemTitle" : "prescriptions.editItemTitle");
            _lblTitle.Text = Text;

            string patientText = _patient.FullName +
                                 (string.IsNullOrWhiteSpace(_patient.Phone) ? string.Empty : " - " + _patient.Phone);

            _lblPatient.Text = L.T("prescriptions.selectedPatient", patientText) + "   |   " +
                               L.T("patients.ageYears", _patient.Age);

            _lblAllergies.Text = _patient.HasAllergies
                ? L.T("prescriptions.allergyBanner", _patient.Allergies)
                : L.T("prescriptions.noAllergies");
            _lblAllergies.ForeColor = _patient.HasAllergies ? UiStyle.Danger : UiStyle.TextMuted;
            _lblAllergies.BackColor = _patient.HasAllergies ? UiStyle.DangerLight : UiStyle.Background;

            _lblMedicine.Text = L.T("prescriptions.medicine");
            _lblIngredientCaption.Text = L.T("prescriptions.activeIngredient");
            _lblFormCaption.Text = L.T("prescriptions.form");
            _lblStrengthCaption.Text = L.T("prescriptions.strength");
            _lblDose.Text = L.T("prescriptions.dose");
            _lblFrequency.Text = L.T("prescriptions.frequency");
            _lblDuration.Text = L.T("prescriptions.duration");
            _lblInstructions.Text = L.T("prescriptions.instructions");

            _txtDose.PlaceholderText = L.T("prescriptions.dosePlaceholder");
            _txtFrequency.PlaceholderText = L.T("prescriptions.frequencyPlaceholder");
            _txtDuration.PlaceholderText = L.T("prescriptions.durationPlaceholder");
            _txtInstructions.PlaceholderText = L.T("prescriptions.instructionsPlaceholder");

            _lblHint.Text = L.T("prescriptions.freeTextHint");
            _lblHint.MaximumSize = new Size(Math.Max(320, ClientSize.Width - 220), 0);

            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");
            _btnSaveMedicine.Text = L.T("prescriptions.saveMedicine");

            // The action button follows the reading direction of the dialog.
            _btnSaveMedicine.Anchor = L.IsRtl ? AnchorStyles.Right : AnchorStyles.Left;

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (Label label in new[]
                     {
                         _lblPatient, _lblAllergies, _lblMedicine, _lblDose, _lblFrequency,
                         _lblDuration, _lblInstructions, _lblError, _lblIngredient, _lblForm,
                         _lblStrength, _lblIngredientCaption, _lblFormCaption, _lblStrengthCaption
                     })
            {
                label.TextAlign = alignment;
            }

            if (string.IsNullOrWhiteSpace(_lblIngredient.Text))
            {
                _lblIngredient.Text = L.T("common.none");
                _lblForm.Text = L.T("common.none");
                _lblStrength.Text = L.T("common.none");
            }
        }

        private static Label CreateFieldLabel(Font font)
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = font,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 6, 0)
            };
        }

        private static Label CreateValueLabel()
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextPrimary,
                BackColor = UiStyle.Background,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(8, 0, 8, 0),
                Margin = new Padding(0, 2, 0, 2)
            };
        }

        private static TextBox CreateInput()
        {
            var input = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 4, 0, 4) };
            UiStyle.StyleTextBox(input);
            return input;
        }

        private string ValueOrNone(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? L.T("common.none") : value!.Trim();
        }

        private static string? NullIfEmpty(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
