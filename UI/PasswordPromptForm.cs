using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Small modal dialog that asks for a new password twice.
    /// Used by the users administration screen ("reset password").
    /// The actual work is done by <see cref="UserBLL.ResetPasswordAsync"/>.
    /// </summary>
    public sealed class PasswordPromptForm : Form
    {
        private readonly int _userId;
        private readonly string _displayName;

        private readonly Label _lblTitle;
        private readonly Label _lblPassword;
        private readonly Label _lblConfirm;
        private readonly Label _lblHint;
        private readonly Label _lblError;
        private readonly TextBox _txtPassword;
        private readonly TextBox _txtConfirm;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private bool _busy;

        public PasswordPromptForm(int userId, string displayName)
        {
            _userId = userId;
            _displayName = string.IsNullOrWhiteSpace(displayName) ? "#" + userId : displayName;

            Text = L.T("users.resetPassword");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(460, 380);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T("users.resetPassword"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblPassword = CreateFieldLabel();
            _lblConfirm = CreateFieldLabel();

            _lblHint = new Label
            {
                Text = L.T("users.passwordHint", PasswordHasher.MinimumPasswordLength),
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblError = new Label
            {
                Text = string.Empty,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _txtPassword = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            _txtConfirm = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            UiStyle.StyleTextBox(_txtPassword);
            UiStyle.StyleTextBox(_txtConfirm);

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 120 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 7,
                Padding = new Padding(24, 18, 24, 18),
                BackColor = UiStyle.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // password label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));    // password box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));         // confirm label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));    // confirm box
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));    // hint
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));    // error
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));    // spacer

            layout.Controls.Add(_lblPassword, 0, 0);
            layout.Controls.Add(_txtPassword, 0, 1);
            layout.Controls.Add(_lblConfirm, 0, 2);
            layout.Controls.Add(_txtConfirm, 0, 3);
            layout.Controls.Add(_lblHint, 0, 4);
            layout.Controls.Add(_lblError, 0, 5);

            Controls.Add(layout);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);
            _txtPassword.Focus();
        }

        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (string.IsNullOrEmpty(_txtPassword.Text))
            {
                _lblError.Text = L.T("login.required");
                _txtPassword.Focus();
                return;
            }

            if (!string.Equals(_txtPassword.Text, _txtConfirm.Text, StringComparison.Ordinal))
            {
                _lblError.Text = L.T("users.passwordMismatch");
                _txtConfirm.Clear();
                _txtConfirm.Focus();
                return;
            }

            SetBusy(true);
            try
            {
                ServiceResult result = await UserBLL.ResetPasswordAsync(
                    _userId, _txtPassword.Text, _txtConfirm.Text);

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                MessageBox.Show(this, result.Message, L.T("common.success"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Password reset failed unexpectedly.", ex);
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
            _txtPassword.Enabled = !busy;
            _txtConfirm.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void ApplyLanguage()
        {
            Text = L.T("users.resetPassword");
            _lblTitle.Text = L.T("users.resetPasswordFor", _displayName);
            _lblPassword.Text = L.T("users.newPassword");
            _lblConfirm.Text = L.T("users.confirmPassword");
            _lblHint.Text = L.T("users.passwordHint", PasswordHasher.MinimumPasswordLength);
            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            Localization.ApplyRtl(this);
        }

        private static Label CreateFieldLabel()
        {
            var label = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 6, 0, 4)
            };
            UiStyle.StyleFieldLabel(label);
            label.Font = UiStyle.BoldFont;
            return label;
        }
    }
}
