using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Forgot password?" dialog of the login screen.
    ///
    /// The user enters his username, his recovery key and a new password twice.
    /// All rules (role check, 5-attempt / 15-minute recovery lockout, PBKDF2,
    /// audit) live in <see cref="RecoveryKeyBLL"/>; the form only collects the
    /// values and shows the localized result.
    ///
    /// On success the password is changed, a NEW recovery key is generated and this
    /// dialog shows it once with <see cref="RecoveryKeyForm"/>.
    /// </summary>
    public sealed class ForgotPasswordForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblSubtitle;
        private readonly Label _lblUsername;
        private readonly Label _lblKey;
        private readonly Label _lblKeyHint;
        private readonly Label _lblPassword;
        private readonly Label _lblConfirm;
        private readonly Label _lblError;

        private readonly TextBox _txtUsername;
        private readonly TextBox _txtKey;
        private readonly TextBox _txtPassword;
        private readonly TextBox _txtConfirm;

        private readonly Button _btnSubmit;
        private readonly Button _btnCancel;

        private bool _languageSubscribed;
        private bool _busy;

        /// <summary>Creates the dialog, optionally with the username of the login screen.</summary>
        public ForgotPasswordForm(string? presetUsername = null)
        {
            Text = L.T("recovery.title");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(580, 590);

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

            _lblSubtitle = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblUsername = CreateFieldLabel();
            _lblKey = CreateFieldLabel();
            _lblPassword = CreateFieldLabel();
            _lblConfirm = CreateFieldLabel();

            _txtUsername = new TextBox { Dock = DockStyle.Fill, MaxLength = UserBLL.MaxUsernameLength };
            _txtKey = new TextBox { Dock = DockStyle.Fill, MaxLength = RecoveryKeyBLL.DisplayLength + 10 };
            _txtPassword = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true, MaxLength = 200 };
            _txtConfirm = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true, MaxLength = 200 };
            UiStyle.StyleTextBox(_txtUsername);
            UiStyle.StyleTextBox(_txtKey);
            UiStyle.StyleTextBox(_txtPassword);
            UiStyle.StyleTextBox(_txtConfirm);

            _txtKey.Font = new Font(UiStyle.MonoFont.FontFamily, 11F, FontStyle.Regular);
            _txtKey.CharacterCasing = CharacterCasing.Upper;

            _lblKeyHint = new Label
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

            _btnSubmit = new RoundedButton { Width = 180 };
            UiStyle.StylePrimaryButton(_btnSubmit);
            _btnSubmit.Click += OnSubmitClick;

            _btnCancel = new RoundedButton { Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnSubmit, _btnCancel);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 11,
                Padding = new Padding(24, 16, 24, 12),
                BackColor = UiStyle.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));   // subtitle
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // username label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // username box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // key label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // key box
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // key hint
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // password label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // password box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // confirm label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // confirm box
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // error + spacer

            var statePanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            _lblError.Dock = DockStyle.Top;
            _lblError.Height = 24;
            statePanel.Controls.Add(_lblError);

            layout.Controls.Add(_lblSubtitle, 0, 0);
            layout.Controls.Add(_lblUsername, 0, 1);
            layout.Controls.Add(_txtUsername, 0, 2);
            layout.Controls.Add(_lblKey, 0, 3);
            layout.Controls.Add(_txtKey, 0, 4);
            layout.Controls.Add(_lblKeyHint, 0, 5);
            layout.Controls.Add(_lblPassword, 0, 6);
            layout.Controls.Add(_txtPassword, 0, 7);
            layout.Controls.Add(_lblConfirm, 0, 8);
            layout.Controls.Add(_txtConfirm, 0, 9);
            layout.Controls.Add(statePanel, 0, 10);

            Controls.Add(layout);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSubmit;
            CancelButton = _btnCancel;

            _txtUsername.Text = presetUsername ?? string.Empty;
        }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            if (!_languageSubscribed)
            {
                Localization.LanguageChanged += HandleLanguageChanged;
                _languageSubscribed = true;
            }

            if (string.IsNullOrWhiteSpace(_txtUsername.Text))
                _txtUsername.Focus();
            else
                _txtKey.Focus();
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_languageSubscribed)
            {
                Localization.LanguageChanged -= HandleLanguageChanged;
                _languageSubscribed = false;
            }

            base.OnFormClosed(e);
        }

        private void HandleLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => HandleLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* closing */ }
                return;
            }

            ApplyLanguage();
            Invalidate(true);
        }

        // ------------------------------------------------------------------
        //  Submit
        // ------------------------------------------------------------------
        private async void OnSubmitClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (string.IsNullOrWhiteSpace(_txtUsername.Text) ||
                string.IsNullOrWhiteSpace(_txtKey.Text) ||
                string.IsNullOrEmpty(_txtPassword.Text) ||
                string.IsNullOrEmpty(_txtConfirm.Text))
            {
                _lblError.Text = L.T("recovery.required");
                return;
            }

            if (_txtPassword.Text.Length < PasswordHasher.MinimumPasswordLength)
            {
                _lblError.Text = L.T("login.passwordTooShort", PasswordHasher.MinimumPasswordLength);
                _txtPassword.Focus();
                return;
            }

            if (!string.Equals(_txtPassword.Text, _txtConfirm.Text, StringComparison.Ordinal))
            {
                _lblError.Text = L.T("login.passwordMismatch");
                _txtConfirm.Clear();
                _txtConfirm.Focus();
                return;
            }

            SetBusy(true);
            try
            {
                ServiceResult<RecoveryKeyIssue> result = await RecoveryKeyBLL.RecoverPasswordAsync(
                    _txtUsername.Text,
                    _txtKey.Text,
                    _txtPassword.Text,
                    _txtConfirm.Text);

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    _txtKey.Focus();
                    _txtKey.SelectAll();
                    return;
                }

                // Defensive: the plaintext new password must not stay in memory longer
                // than necessary inside the form.
                _txtPassword.Clear();
                _txtConfirm.Clear();

                // The new recovery key is shown once (the old one is now invalid).
                if (result.Data != null && !string.IsNullOrEmpty(result.Data.RecoveryKey))
                {
                    using var keyForm = new RecoveryKeyForm(result.Data.Username, result.Data.RecoveryKey);
                    keyForm.ShowDialog(this);
                }

                MessageBox.Show(this, result.Message, L.T("common.success"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Password recovery failed unexpectedly.", ex);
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
            _txtUsername.Enabled = !busy;
            _txtKey.Enabled = !busy;
            _txtPassword.Enabled = !busy;
            _txtConfirm.Enabled = !busy;
            _btnSubmit.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T("recovery.title");
            _lblTitle.Text = L.T("recovery.title");
            _lblSubtitle.Text = L.T("recovery.subtitle");
            _lblUsername.Text = L.T("login.username");
            _lblKey.Text = L.T("recovery.keyLabel");
            _lblKeyHint.Text = L.T("recovery.keyHint");
            _lblPassword.Text = L.T("login.newPassword");
            _lblConfirm.Text = L.T("login.confirmPassword");
            _btnSubmit.Text = L.T("recovery.submit");
            _btnCancel.Text = L.T("common.cancel");

            _txtKey.PlaceholderText = L.T("recovery.keyPlaceholder");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblSubtitle.TextAlign = alignment;
            _lblKeyHint.TextAlign = alignment;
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
