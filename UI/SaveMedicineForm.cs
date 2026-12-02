using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Save medicine to the dictionary" dialog, opened from the prescription
    /// item dialog when the typed medicine is not in dbo.EgyptianMedicines.
    ///
    ///  - only the name is required; the active ingredient, the form and the
    ///    strength are optional,
    ///  - the dialog never touches SQL: <see cref="MedicineBLL.SaveAsync"/> checks
    ///    the permission (<see cref="Permission.MedicinesManage"/>, Doctor), the
    ///    max lengths, the duplicate trade name rule and writes the audit entry,
    ///  - a duplicate name keeps the dialog open with every entered value intact,
    ///  - the caller (prescription item dialog) refreshes its catalogue when
    ///    <see cref="SavedMedicine"/> is set.
    /// </summary>
    public sealed class SaveMedicineForm : Form
    {
        /// <summary>One caption + input pair of the dialog body.</summary>
        private sealed class FieldRow
        {
            public Label Caption { get; init; } = new Label();
            public TextBox Input { get; init; } = new TextBox();
            public string Key { get; init; } = string.Empty;
        }

        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblHint;
        private readonly Label _lblError;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private readonly FieldRow _name;
        private readonly FieldRow _ingredient;
        private readonly FieldRow _form;
        private readonly FieldRow _strength;

        private bool _busy;

        /// <summary>
        /// Creates the dialog. The preset values come from the medicine text the
        /// doctor already typed, so nothing has to be entered twice.
        /// </summary>
        public SaveMedicineForm(
            string? presetName = null,
            string? presetIngredient = null,
            string? presetForm = null,
            string? presetStrength = null)
        {
            Text = L.T("prescriptions.saveMedicineTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(620, 430);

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

            // ---------------- Fields ----------------
            _name = CreateField("medicines.tradeNameEn");
            _ingredient = CreateField("medicines.activeIngredient");
            _form = CreateField("medicines.form");
            _strength = CreateField("medicines.strength");

            _lblHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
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

            _btnSave = new RoundedButton { Text = L.T("prescriptions.saveMedicine"), Width = 180 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 7,
                Padding = new Padding(24, 14, 24, 10),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            for (int row = 0; row < 4; row++)
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));

            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));   // hint
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // error
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // filler

            AddField(body, _name, 0);
            AddField(body, _ingredient, 1);
            AddField(body, _form, 2);
            AddField(body, _strength, 3);

            body.Controls.Add(_lblHint, 0, 4);
            body.SetColumnSpan(_lblHint, 2);
            body.Controls.Add(_lblError, 0, 5);
            body.SetColumnSpan(_lblError, 2);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // Preset values (the typed name is never lost).
            _name.Input.Text = (presetName ?? string.Empty).Trim();
            _ingredient.Input.Text = (presetIngredient ?? string.Empty).Trim();
            _form.Input.Text = (presetForm ?? string.Empty).Trim();
            _strength.Input.Text = (presetStrength ?? string.Empty).Trim();

            ApplyLanguage();

            // Doctor only: the button is hidden without the dictionary permission,
            // and the BLL refuses the save anyway.
            if (!PermissionService.CurrentUserCan(Permission.MedicinesManage))
            {
                _lblError.Text = L.T("msg.noPermission");
                _btnSave.Enabled = false;
            }

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>The medicine as stored by the dictionary (null until the save succeeded).</summary>
        public Medicine? SavedMedicine { get; private set; }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            Localization.ApplyRtl(this);
            _name.Input.Focus();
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
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            var medicine = new Medicine
            {
                TradeNameEn = _name.Input.Text.Trim(),
                TradeNameAr = string.Empty, // optional in the schema: left empty here
                ActiveIngredient = NullIfEmpty(_ingredient.Input.Text),
                Form = NullIfEmpty(_form.Input.Text),
                Strength = NullIfEmpty(_strength.Input.Text)
            };

            ServiceResult validation = MedicineBLL.Validate(medicine);
            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                _name.Input.Focus();
                return;
            }

            SetBusy(true);
            try
            {
                // Duplicate trade name, max lengths, permission and audit log are
                // all enforced by the BLL; a failure keeps this dialog open.
                ServiceResult<Medicine> saved = await MedicineBLL.SaveAsync(medicine);

                if (!saved.Success || saved.Data == null)
                {
                    _lblError.Text = saved.Message;
                    return;
                }

                SavedMedicine = saved.Data;
                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the medicine from the prescription item dialog failed.", ex);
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

            foreach (FieldRow field in Fields())
                field.Input.Enabled = !busy;

            _btnSave.Enabled = !busy && PermissionService.CurrentUserCan(Permission.MedicinesManage);
            _btnCancel.Enabled = !busy;
            UseWaitCursor = busy;
        }

        private FieldRow[] Fields()
        {
            return new[] { _name, _ingredient, _form, _strength };
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T("prescriptions.saveMedicineTitle");
            _lblTitle.Text = Text;

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (FieldRow field in Fields())
            {
                field.Caption.Text = L.T(field.Key);
                field.Caption.TextAlign = alignment;
            }

            _lblHint.Text = L.T("medicines.nameHint");
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            _btnSave.Text = L.T("prescriptions.saveMedicine");
            _btnCancel.Text = L.T("common.cancel");
        }

        // ------------------------------------------------------------------
        //  Factories
        // ------------------------------------------------------------------
        private static FieldRow CreateField(string localizationKey)
        {
            var input = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 8) };
            UiStyle.StyleTextBox(input);

            var caption = new Label
            {
                Text = L.T(localizationKey),
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 8, 0)
            };

            return new FieldRow { Caption = caption, Input = input, Key = localizationKey };
        }

        private static void AddField(TableLayoutPanel panel, FieldRow field, int row)
        {
            panel.Controls.Add(field.Caption, 0, row);
            panel.Controls.Add(field.Input, 1, row);
        }

        private static string? NullIfEmpty(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }
    }
}
