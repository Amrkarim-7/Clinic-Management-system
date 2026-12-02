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
    /// Login window (username + password + runtime language switch).
    ///
    /// The form only talks to <see cref="AuthBLL"/>; it never touches SQL and
    /// never decides permissions. On success the dialog returns
    /// <see cref="DialogResult.OK"/> and <see cref="Session"/> is already signed in.
    /// </summary>
    public sealed class LoginForm : Form
    {
        private const int BrandWidth = 340;

        private readonly Panel _brandPanel;
        private readonly Label _lblBrandTitle;
        private readonly Label _lblBrandSubtitle;
        private readonly Button _btnLanguage;

        private readonly Label _lblTitle;
        private readonly Label _lblSubtitle;
        private readonly Label _lblUsername;
        private readonly Label _lblPassword;
        private readonly Label _lblClinic;
        private readonly Label _lblError;
        private readonly Label _lblHint;

        private readonly TextBox _txtUsername;
        private readonly TextBox _txtPassword;
        private readonly Button _btnLogin;
        private readonly Button _btnForgot;

        private bool _languageSubscribed;
        private bool _busy;

        public LoginForm()
        {
            Text = L.T("app.title");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedSingle;
            MaximizeBox = false;
            MinimizeBox = true;
            ShowInTaskbar = true;
            ClientSize = new Size(880, 520);
            KeyPreview = true;

            // ---------------- Brand panel (maroon) ----------------
            _lblBrandTitle = new Label
            {
                Text = L.T("app.title"),
                Font = new Font("Segoe UI", 18F, FontStyle.Bold),
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 120,
                TextAlign = ContentAlignment.BottomCenter,
                BackColor = Color.Transparent,
                Padding = new Padding(16, 0, 16, 10)
            };

            _lblBrandSubtitle = new Label
            {
                Text = L.T("login.subtitle"),
                Font = UiStyle.DefaultFont,
                ForeColor = Color.FromArgb(245, 220, 220),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 40,
                TextAlign = ContentAlignment.TopCenter,
                BackColor = Color.Transparent
            };

            _btnLanguage = new RoundedButton
            {
                Text = L.T("main.switchToEnglish"),
                AutoSize = false,
                Width = 140,
                Height = 34,
                FlatStyle = FlatStyle.Flat,
                BackColor = UiStyle.MaroonDark,
                ForeColor = UiStyle.White,
                Font = UiStyle.SmallFont,
                Cursor = Cursors.Hand,
                UseVisualStyleBackColor = false,
                Anchor = AnchorStyles.Bottom
            };
            _btnLanguage.FlatAppearance.BorderSize = 1;
            _btnLanguage.FlatAppearance.BorderColor = Color.FromArgb(190, 120, 120);
            _btnLanguage.Click += OnLanguageClick;

            var brandBottom = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 70,
                BackColor = Color.Transparent
            };
            brandBottom.Controls.Add(_btnLanguage);
            brandBottom.Resize += (_, _) =>
            {
                _btnLanguage.Left = (brandBottom.ClientSize.Width - _btnLanguage.Width) / 2;
                _btnLanguage.Top = (brandBottom.ClientSize.Height - _btnLanguage.Height) / 2;
            };

            var brandSpacer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = Color.Transparent
            };

            _brandPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = BrandWidth,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(24, 0, 24, 0)
            };
            _brandPanel.Controls.Add(brandSpacer);
            _brandPanel.Controls.Add(_lblBrandSubtitle);
            _brandPanel.Controls.Add(_lblBrandTitle);
            _brandPanel.Controls.Add(brandBottom);

            // ---------------- Login form ----------------
            _lblTitle = new Label
            {
                Text = L.T("login.title"),
                Font = new Font("Segoe UI", 18F, FontStyle.Bold),
                ForeColor = UiStyle.Maroon,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 4)
            };

            _lblSubtitle = new Label
            {
                Text = L.T("login.subtitle"),
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextMuted,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 18)
            };

            _lblUsername = CreateFieldLabel();
            _lblPassword = CreateFieldLabel();

            _lblClinic = new Label
            {
                Text = string.Empty,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Maroon,
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 10, 0, 0)
            };

            _lblError = new Label
            {
                Text = string.Empty,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 6, 0, 6)
            };

            _lblHint = new Label
            {
                Text = string.Empty,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                AutoSize = true,
                MaximumSize = new Size(420, 0),
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 8, 0, 0)
            };

            _txtUsername = new TextBox
            {
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 0, 0, 10)
            };
            UiStyle.StyleTextBox(_txtUsername);

            _txtPassword = new TextBox
            {
                Dock = DockStyle.Fill,
                UseSystemPasswordChar = true,
                Margin = new Padding(0, 0, 0, 10)
            };
            UiStyle.StyleTextBox(_txtPassword);

            _btnLogin = new RoundedButton
            {
                Text = L.T("login.button"),
                Dock = DockStyle.Fill,
                Margin = new Padding(0, 6, 0, 0)
            };
            UiStyle.StylePrimaryButton(_btnLogin);
            _btnLogin.Height = 44;
            _btnLogin.Click += OnLoginClick;

            // "Forgot password?" link: opens the recovery-key dialog.
            _btnForgot = new RoundedButton
            {
                Text = L.T("login.forgotPassword"),
                AutoSize = false,
                Width = 210,
                Height = 28,
                Cursor = Cursors.Hand,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 4, 0, 0)
            };
            UiStyle.StyleLinkButton(_btnForgot);
            _btnForgot.Click += OnForgotPasswordClick;

            var formLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 13,
                BackColor = UiStyle.White,
                Padding = new Padding(48, 40, 48, 24)
            };
            formLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // title
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // subtitle
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // username label
            formLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F)); // username box
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // password label
            formLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F)); // password box
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // clinic
            formLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F)); // error
            formLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 50F)); // login button
            formLayout.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F)); // forgot password link
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // hint
            formLayout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // spacer
            formLayout.RowStyles.Add(new RowStyle(SizeType.AutoSize));   // version

            formLayout.Controls.Add(_lblTitle, 0, 0);
            formLayout.Controls.Add(_lblSubtitle, 0, 1);
            formLayout.Controls.Add(_lblUsername, 0, 2);
            formLayout.Controls.Add(_txtUsername, 0, 3);
            formLayout.Controls.Add(_lblPassword, 0, 4);
            formLayout.Controls.Add(_txtPassword, 0, 5);
            formLayout.Controls.Add(_lblClinic, 0, 6);
            formLayout.Controls.Add(_lblError, 0, 7);
            formLayout.Controls.Add(_btnLogin, 0, 8);
            formLayout.Controls.Add(_btnForgot, 0, 9);
            formLayout.Controls.Add(_lblHint, 0, 10);

            var versionLabel = new Label
            {
                Text = L.T("app.version") + " 1.0.0",
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                AutoSize = true,
                Anchor = AnchorStyles.Left
            };
            formLayout.Controls.Add(versionLabel, 0, 12);

            var contentPanel = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiStyle.White
            };
            contentPanel.Controls.Add(formLayout);

            // Fill control first, then the docked brand panel takes its space.
            Controls.Add(contentPanel);
            Controls.Add(_brandPanel);

            AcceptButton = _btnLogin;
        }

        /// <summary>True while an authentication is running.</summary>
        private bool IsBusy => _busy;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnShown(EventArgs e)
        {
            base.OnShown(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            _txtUsername.Focus();
            await LoadClinicHintAsync();
        }

        private async Task LoadClinicHintAsync()
        {
            try
            {
                string clinic = await AuthBLL.GetDefaultClinicNameAsync();
                if (!string.IsNullOrWhiteSpace(clinic))
                    _lblClinic.Text = L.T("login.clinic") + ": " + clinic;
            }
            catch (Exception ex)
            {
                Logger.Error("Could not read the clinic name for the login screen.", ex);
            }
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!_languageSubscribed)
            {
                Localization.LanguageChanged += HandleLanguageChanged;
                _languageSubscribed = true;
            }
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

        // ------------------------------------------------------------------
        //  Login
        // ------------------------------------------------------------------
        private async void OnLoginClick(object? sender, EventArgs e)
        {
            await SignInAsync();
        }

        private async Task SignInAsync()
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (string.IsNullOrWhiteSpace(_txtUsername.Text))
            {
                _lblError.Text = L.T("login.required");
                _txtUsername.Focus();
                return;
            }

            if (string.IsNullOrEmpty(_txtPassword.Text))
            {
                _lblError.Text = L.T("login.required");
                _txtPassword.Focus();
                return;
            }

            SetBusy(true);
            try
            {
                ServiceResult<User> result = await AuthBLL.LoginAsync(_txtUsername.Text, _txtPassword.Text);

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    _txtPassword.Clear();
                    _txtPassword.Focus();
                    return;
                }

                // Show the clinic of the authenticated user (MainForm keeps showing it).
                string clinicName = result.Data?.ClinicName ?? string.Empty;
                _lblClinic.Text = L.T("login.clinic") + ": " +
                                  (string.IsNullOrWhiteSpace(clinicName) ? L.T("common.none") : clinicName);

                // A Doctor / SuperAdmin who had no recovery key received one during
                // the login: it is shown exactly once here and then dropped from memory.
                User? user = result.Data;
                if (user != null && !string.IsNullOrEmpty(user.IssuedRecoveryKey))
                {
                    string issuedKey = user.IssuedRecoveryKey!;
                    user.IssuedRecoveryKey = null;

                    using var keyForm = new RecoveryKeyForm(user.DisplayName, issuedKey);
                    keyForm.ShowDialog(this);
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Login failed unexpectedly.", ex);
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
            _btnLogin.Enabled = !busy;
            _btnForgot.Enabled = !busy;
            _btnLanguage.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        /// <summary>
        /// Opens the password-recovery dialog (username + recovery key + new password).
        /// A Receptionist is told to ask the doctor (rule enforced by the BLL).
        /// </summary>
        private void OnForgotPasswordClick(object? sender, EventArgs e)
        {
            _lblError.Text = string.Empty;

            using var form = new ForgotPasswordForm(_txtUsername.Text.Trim());
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                _txtPassword.Clear();
                _txtPassword.Focus();
            }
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
            Text = L.T("app.title");
            _lblBrandTitle.Text = L.T("app.title");
            _lblBrandSubtitle.Text = L.T("login.subtitle");
            _btnLanguage.Text = L.IsRtl ? L.T("main.switchToEnglish") : L.T("main.switchToArabic");

            _lblTitle.Text = L.T("login.title");
            _lblSubtitle.Text = L.T("login.subtitle");
            _lblUsername.Text = L.T("login.username");
            _lblPassword.Text = L.T("login.password");
            _btnLogin.Text = L.T("login.button");
            _btnForgot.Text = L.T("login.forgotPassword");
            _lblHint.Text = L.T("login.firstRunHint");

            // The brand panel sits on the left in English and on the right in Arabic.
            // A form with RightToLeftLayout mirrors its docked children, so DockStyle.Left
            // is correct in both directions (the mirroring puts it on the right in RTL).
            _brandPanel.Dock = DockStyle.Left;

            _lblBrandTitle.TextAlign = ContentAlignment.BottomCenter;
            _lblBrandSubtitle.TextAlign = ContentAlignment.TopCenter;

            ContentAlignment errorAlignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblError.TextAlign = errorAlignment;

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
