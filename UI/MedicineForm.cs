using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Add / edit medicine" dialog of the global catalogue
    /// (dbo.EgyptianMedicines).
    ///
    /// The dialog only collects the values; every rule (permissions, max
    /// lengths, duplicate trade name, audit log) is enforced by
    /// <see cref="MedicineBLL.SaveAsync"/>.
    /// </summary>
    public sealed class MedicineForm : Form
    {
        private sealed class FieldRow
        {
            public Label Caption { get; init; } = new Label();
            public TextBox Input { get; init; } = new TextBox();
            public string Key { get; init; } = string.Empty;
        }

        private readonly Medicine _medicine;
        private readonly bool _isNew;
        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblError;
        private readonly Label _lblHint;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private readonly FieldRow _nameEn;
        private readonly FieldRow _nameAr;
        private readonly FieldRow _ingredient;
        private readonly FieldRow _form;
        private readonly FieldRow _strength;

        private bool _busy;

        public MedicineForm(Medicine? existing = null)
        {
            _medicine = existing ?? new Medicine();
            _isNew = existing == null || existing.MedicineID <= 0;

            Text = L.T(_isNew ? "medicines.add" : "medicines.edit");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(620, 470);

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
            _nameEn = CreateField("medicines.tradeNameEn");
            _nameAr = CreateField("medicines.tradeNameAr");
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

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 140 };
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
                RowCount = 8,
                Padding = new Padding(24, 14, 24, 10),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            for (int row = 0; row < 5; row++)
                body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));

            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // hint
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // error
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // filler

            AddField(body, _nameEn, 0);
            AddField(body, _nameAr, 1);
            AddField(body, _ingredient, 2);
            AddField(body, _form, 3);
            AddField(body, _strength, 4);

            body.Controls.Add(_lblHint, 0, 5);
            body.SetColumnSpan(_lblHint, 2);
            body.Controls.Add(_lblError, 0, 6);
            body.SetColumnSpan(_lblError, 2);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // ---------------- Existing values ----------------
            _nameEn.Input.Text = _medicine.TradeNameEn;
            _nameAr.Input.Text = _medicine.TradeNameAr;
            _ingredient.Input.Text = _medicine.ActiveIngredient;
            _form.Input.Text = _medicine.Form;
            _strength.Input.Text = _medicine.Strength;

            ApplyLanguage();
            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>The saved medicine (null until the save succeeded).</summary>
        public Medicine? SavedMedicine { get; private set; }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Localization.ApplyRtl(this);
            _nameEn.Input.Focus();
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
                MedicineID = _medicine.MedicineID,
                TradeNameEn = _nameEn.Input.Text.Trim(),
                TradeNameAr = _nameAr.Input.Text.Trim(),
                ActiveIngredient = NullIfEmpty(_ingredient.Input.Text),
                Form = NullIfEmpty(_form.Input.Text),
                Strength = NullIfEmpty(_strength.Input.Text)
            };

            ServiceResult validation = MedicineBLL.Validate(medicine);
            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                _nameEn.Input.Focus();
                return;
            }

            SetBusy(true);
            try
            {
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
                Logger.Error("Saving the medicine failed.", ex);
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

            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;
            UseWaitCursor = busy;
        }

        private FieldRow[] Fields()
        {
            return new[] { _nameEn, _nameAr, _ingredient, _form, _strength };
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T(_isNew ? "medicines.add" : "medicines.edit");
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
            _lblError.Text = string.Empty;

            _btnSave.Text = L.T("common.save");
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
