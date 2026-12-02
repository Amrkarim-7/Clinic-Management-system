using System;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// One-time first-run setup.
    ///
    /// The Phase 1 seed creates a SuperAdmin whose password hash is a placeholder.
    /// This dialog asks for the administrator username (pre-filled with the seeded
    /// name, "admin" when the account does not exist) and a new password, then
    /// stores a real PBKDF2 hash so the account becomes usable.
    /// </summary>
    public sealed class FirstRunSetupForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblIntro;
        private readonly Label _lblUsername;
        private readonly Label _lblPassword;
        private readonly Label _lblConfirm;
        private readonly Label _lblHint;
        private readonly Label _lblError;
        private readonly TextBox _txtUsername;
        private readonly TextBox _txtPassword;
        private readonly TextBox _txtConfirm;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;
        private readonly Button _btnLanguage;

        private bool _languageSubscribed;
        private bool _busy;

        public FirstRunSetupForm()
        {
            Text = L.T("login.firstRunTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            ClientSize = new Size(560, 520);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 72,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(20, 0, 20, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T("login.firstRunTitle"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };

            _btnLanguage = new RoundedButton
            {
                Text = L.T("main.switchToEnglish"),
                AutoSize = false,
                Width = 96,
                Height = 32,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiStyle.Maroon,
                ForeColor = UiStyle.White,
                Font = UiStyle.SmallFont,
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Right,
                UseVisualStyleBackColor = false
            };
            _btnLanguage.FlatAppearance.BorderSize = 1;
            _btnLanguage.FlatAppearance.BorderColor = Color.FromArgb(190, 120, 120);
            _btnLanguage.Click += OnLanguageClick;

            var headerLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerLayout.Controls.Add(_lblTitle, 0, 0);
            headerLayout.Controls.Add(_btnLanguage, 1, 0);
            header.Controls.Add(headerLayout);

            // ---------------- Body ----------------
            _lblIntro = new Label
            {
                Text = L.T("login.firstRunText"),
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextMuted,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblUsername = CreateFieldLabel();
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

            _txtUsername = new TextBox { Dock = DockStyle.Fill };
            _txtPassword = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            _txtConfirm = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            UiStyle.StyleTextBox(_txtUsername);
            UiStyle.StyleTextBox(_txtPassword);
            UiStyle.StyleTextBox(_txtConfirm);

            _btnSave = new RoundedButton { Text = L.T("common.save"), Width = 130 };
            UiStyle.StylePrimaryButton(_btnSave);
            _btnSave.Click += OnSaveClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttonPanel = UiStyle.CreateDialogButtonBar(_btnSave, _btnCancel);

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 10,
                Padding = new Padding(28, 20, 28, 20),
                BackColor = UiStyle.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 58F));   // intro
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // username label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // username box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // password label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // password box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // confirm label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // confirm box
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // error
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));   // password hint
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // spacer

            layout.Controls.Add(_lblIntro, 0, 0);
            layout.Controls.Add(_lblUsername, 0, 1);
            layout.Controls.Add(_txtUsername, 0, 2);
            layout.Controls.Add(_lblPassword, 0, 3);
            layout.Controls.Add(_txtPassword, 0, 4);
            layout.Controls.Add(_lblConfirm, 0, 5);
            layout.Controls.Add(_txtConfirm, 0, 6);
            layout.Controls.Add(_lblError, 0, 7);
            layout.Controls.Add(_lblHint, 0, 8);

            Controls.Add(layout);
            Controls.Add(buttonPanel);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;
        }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!_languageSubscribed)
            {
                Localization.LanguageChanged += HandleLanguageChanged;
                _languageSubscribed = true;
            }

            ApplyLanguage();
            Localization.ApplyRtl(this);

            LoadUsernameAsync();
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

        private async void LoadUsernameAsync()
        {
            try
            {
                string username = await AuthBLL.GetPendingSetupUsernameAsync();
                if (string.IsNullOrWhiteSpace(_txtUsername.Text))
                    _txtUsername.Text = username;

                _txtUsername.Focus();
            }
            catch (Exception ex)
            {
                Logger.Error("Could not read the pending administrator username.", ex);
            }
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (string.IsNullOrWhiteSpace(_txtPassword.Text))
            {
                _lblError.Text = L.T("login.required");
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
                ServiceResult<User> result = await AuthBLL.SetupSuperAdminAsync(
                    _txtUsername.Text,
                    _txtPassword.Text,
                    _txtConfirm.Text);

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                MessageBox.Show(this, L.T("login.setupComplete"), L.T("common.success"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("First-run setup failed unexpectedly.", ex);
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
            _txtPassword.Enabled = !busy;
            _txtConfirm.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnLanguage.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // ------------------------------------------------------------------
        //  Language
        // ------------------------------------------------------------------
        private void OnLanguageClick(object? sender, EventArgs e)
        {
            L.SetLanguage(L.IsRtl ? Localization.English : Localization.Arabic);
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

        private void ApplyLanguage()
        {
            Text = L.T("login.firstRunTitle");
            _lblTitle.Text = L.T("login.firstRunTitle");
            _btnLanguage.Text = L.IsRtl ? L.T("main.switchToEnglish") : L.T("main.switchToArabic");

            _lblIntro.Text = L.T("login.firstRunText");
            _lblUsername.Text = L.T("login.adminUsername");
            _lblPassword.Text = L.T("login.newPassword");
            _lblConfirm.Text = L.T("login.confirmPassword");
            _lblHint.Text = L.T("users.passwordHint", PasswordHasher.MinimumPasswordLength);
            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblIntro.TextAlign = alignment;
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
