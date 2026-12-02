using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Add / edit expense" dialog of the Expenses module.
    ///
    /// The dialog only collects the values; every rule (permissions, amount and
    /// date limits, text lengths, audit log) is enforced by
    /// <see cref="ExpenseBLL"/>.
    /// </summary>
    public sealed class ExpenseForm : Form
    {
        private sealed class FieldRow
        {
            public Label Caption { get; init; } = new Label();
            public Control Input { get; init; } = new TextBox();
            public string Key { get; init; } = string.Empty;
        }

        private readonly Expense _expense;
        private readonly bool _isNew;
        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblError;
        private readonly Label _lblHint;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private readonly FieldRow _itemName;
        private readonly FieldRow _expenseDate;
        private readonly FieldRow _amount;
        private readonly FieldRow _description;

        private bool _busy;

        public ExpenseForm(Expense? existing = null)
        {
            _expense = existing ?? new Expense
            {
                ExpenseDate = DateTime.Today
            };
            _isNew = existing == null || existing.ExpenseID <= 0;

            Text = L.T(_isNew ? "expenses.add" : "expenses.edit");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(640, 430);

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
            _itemName = CreateTextField("expenses.itemName");

            var datePicker = new DateTimePicker
            {
                Dock = DockStyle.Fill,
                Format = DateTimePickerFormat.Custom,
                CustomFormat = Localization.DatePattern,
                Margin = new Padding(0, 8, 0, 8)
            };
            UiStyle.StyleTextBox(datePicker);
            _expenseDate = new FieldRow
            {
                Caption = CreateCaption("expenses.date"),
                Input = datePicker,
                Key = "expenses.date"
            };

            var amountInput = new NumericUpDown
            {
                Dock = DockStyle.Fill,
                DecimalPlaces = 2,
                Minimum = 0m,
                Maximum = ExpenseBLL.MaxAmount,
                Increment = 10m,
                ThousandsSeparator = true,
                Margin = new Padding(0, 8, 0, 8)
            };
            UiStyle.StyleTextBox(amountInput);
            _amount = new FieldRow
            {
                Caption = CreateCaption("expenses.amount"),
                Input = amountInput,
                Key = "expenses.amount"
            };

            var descriptionInput = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ScrollBars = ScrollBars.Vertical,
                MaxLength = ExpenseBLL.MaxDescriptionLength,
                Margin = new Padding(0, 8, 0, 8)
            };
            UiStyle.StyleTextBox(descriptionInput);
            descriptionInput.Height = 74;
            _description = new FieldRow
            {
                Caption = CreateCaption("expenses.description"),
                Input = descriptionInput,
                Key = "expenses.description"
            };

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
                RowCount = 7,
                Padding = new Padding(24, 14, 24, 10),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 190F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // item
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // date
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // amount
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 104F));  // description
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // hint
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // error
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // filler

            AddField(body, _itemName, 0);
            AddField(body, _expenseDate, 1);
            AddField(body, _amount, 2);
            AddField(body, _description, 3);

            body.Controls.Add(_lblHint, 0, 4);
            body.SetColumnSpan(_lblHint, 2);
            body.Controls.Add(_lblError, 0, 5);
            body.SetColumnSpan(_lblError, 2);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            // ---------------- Existing values ----------------
            _itemName.Input.Text = _expense.ItemName;
            datePicker.Value = ClampDate(_expense.ExpenseDate);
            amountInput.Value = Math.Min(ExpenseBLL.MaxAmount, Math.Max(0m, _expense.Amount));
            descriptionInput.Text = _expense.Description;

            ApplyLanguage();
            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>The saved expense (null until the save succeeded).</summary>
        public Expense? SavedExpense { get; private set; }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Localization.ApplyRtl(this);
            _itemName.Input.Focus();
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

            var expense = new Expense
            {
                ExpenseID = _expense.ExpenseID,
                ClinicID = _expense.ClinicID,
                CreatedBy = _expense.CreatedBy,
                ItemName = _itemName.Input.Text,
                ExpenseDate = ((DateTimePicker)_expenseDate.Input).Value.Date,
                Amount = ((NumericUpDown)_amount.Input).Value,
                Description = string.IsNullOrWhiteSpace(_description.Input.Text)
                    ? null
                    : _description.Input.Text.Trim()
            };

            // Inline validation first so the user sees the error without a round trip.
            ServiceResult validation = ExpenseBLL.Validate(expense);
            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                _itemName.Input.Focus();
                return;
            }

            SetBusy(true);
            try
            {
                if (_isNew)
                {
                    ServiceResult<Expense> created = await ExpenseBLL.CreateAsync(expense);

                    if (!created.Success || created.Data == null)
                    {
                        _lblError.Text = created.Message;
                        return;
                    }

                    SavedExpense = created.Data;
                }
                else
                {
                    ServiceResult updated = await ExpenseBLL.UpdateAsync(expense);

                    if (!updated.Success)
                    {
                        _lblError.Text = updated.Message;
                        return;
                    }

                    SavedExpense = expense;
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the expense failed.", ex);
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
            return new[] { _itemName, _expenseDate, _amount, _description };
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T(_isNew ? "expenses.add" : "expenses.edit");
            _lblTitle.Text = Text;

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            foreach (FieldRow field in Fields())
            {
                field.Caption.Text = L.T(field.Key);
                field.Caption.TextAlign = alignment;
            }

            _lblHint.Text = L.T("expenses.formHint");
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            if (_itemName.Input is TextBox itemInput)
                itemInput.PlaceholderText = L.T("expenses.itemPlaceholder");

            if (_description.Input is TextBox descriptionInput)
                descriptionInput.PlaceholderText = L.T("expenses.descriptionPlaceholder");

            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");
        }

        // ------------------------------------------------------------------
        //  Factories
        // ------------------------------------------------------------------
        private FieldRow CreateTextField(string localizationKey)
        {
            var input = new TextBox
            {
                Dock = DockStyle.Fill,
                MaxLength = ExpenseBLL.MaxItemNameLength,
                Margin = new Padding(0, 8, 0, 8)
            };
            UiStyle.StyleTextBox(input);

            return new FieldRow
            {
                Caption = CreateCaption(localizationKey),
                Input = input,
                Key = localizationKey
            };
        }

        private static Label CreateCaption(string localizationKey)
        {
            return new Label
            {
                Text = L.T(localizationKey),
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 8, 0)
            };
        }

        private static void AddField(TableLayoutPanel panel, FieldRow field, int row)
        {
            panel.Controls.Add(field.Caption, 0, row);
            panel.Controls.Add(field.Input, 1, row);
        }

        /// <summary>Keeps the picker inside its valid range whatever the stored date is.</summary>
        private static DateTime ClampDate(DateTime value)
        {
            if (value < DateTimePicker.MinimumDateTime) return DateTime.Today;
            if (value > DateTimePicker.MaximumDateTime) return DateTime.Today;
            return value;
        }
    }
}
