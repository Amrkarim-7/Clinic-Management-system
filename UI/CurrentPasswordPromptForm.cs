using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Small modal dialog that asks for the CURRENT password before a sensitive
    /// action (generating a new recovery key from the settings screen).
    ///
    /// The dialog never verifies anything itself: the entered value is handed to
    /// <see cref="ClinicManagement.BLL.RecoveryKeyBLL.RegenerateForCurrentUserAsync"/>,
    /// which checks it against the stored PBKDF2 hash.
    /// </summary>
    public sealed class CurrentPasswordPromptForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblPassword;
        private readonly Label _lblHint;
        private readonly Label _lblError;
        private readonly TextBox _txtPassword;
        private readonly Button _btnOk;
        private readonly Button _btnCancel;

        public CurrentPasswordPromptForm()
        {
            Text = L.T("recovery.requestTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(480, 300);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblPassword = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 6, 0, 4)
            };
            UiStyle.StyleFieldLabel(_lblPassword);
            _lblPassword.Font = UiStyle.BoldFont;

            _lblHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblError = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _txtPassword = new TextBox
            {
                Dock = DockStyle.Fill,
                UseSystemPasswordChar = true,
                MaxLength = 200
            };
            UiStyle.StyleTextBox(_txtPassword);

            _btnOk = new RoundedButton { Width = 130 };
            UiStyle.StylePrimaryButton(_btnOk);
            _btnOk.Click += OnOkClick;

            _btnCancel = new RoundedButton { Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnOk, _btnCancel);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                Padding = new Padding(24, 18, 24, 12),
                BackColor = UiStyle.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // hint (top)
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // password label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // password box
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // error
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // spacer
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // hint bottom

            layout.Controls.Add(_lblPassword, 0, 1);
            layout.Controls.Add(_txtPassword, 0, 2);
            layout.Controls.Add(_lblError, 0, 3);
            layout.Controls.Add(_lblHint, 0, 5);

            Controls.Add(layout);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnOk;
            CancelButton = _btnCancel;
        }

        /// <summary>The password typed by the user (available after DialogResult.OK).</summary>
        public string Password => _txtPassword.Text;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);
            _txtPassword.Focus();
        }

        private void OnOkClick(object? sender, EventArgs e)
        {
            if (string.IsNullOrEmpty(_txtPassword.Text))
            {
                _lblError.Text = L.T("recovery.currentPasswordRequired");
                _txtPassword.Focus();
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        private void ApplyLanguage()
        {
            Text = L.T("recovery.requestTitle");
            _lblTitle.Text = L.T("recovery.requestTitle");
            _lblPassword.Text = L.T("recovery.currentPassword");
            _lblHint.Text = L.T("recovery.currentPasswordHint");
            _btnOk.Text = L.T("common.ok");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            Localization.ApplyRtl(this);
        }
    }
}
