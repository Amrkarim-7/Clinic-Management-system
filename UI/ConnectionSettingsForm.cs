using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// First-run / maintenance window that lets the user enter the SQL Server
    /// server and database, test the connection and save it to appsettings.json.
    ///
    /// Shown by Program before the main window when no connection is configured
    /// or when the saved connection cannot be opened.
    /// </summary>
    public sealed class ConnectionSettingsForm : Form
    {
        private enum StatusKind
        {
            None,
            Testing,
            Success,
            Failure,
            Saved
        }

        private readonly bool _firstRun;

        private readonly Label _lblHeaderTitle;
        private readonly Button _btnLanguage;

        private readonly TableLayoutPanel _layout;
        private readonly Label _lblServer;
        private readonly Label _lblHint;
        private readonly Label _lblDatabase;
        private readonly Label _lblAuthentication;
        private readonly Label _lblUser;
        private readonly Label _lblPassword;
        private readonly Label _lblTimeout;
        private readonly Label _lblNote;
        private readonly Label _lblStatus;

        private readonly TextBox _txtServer;
        private readonly TextBox _txtDatabase;
        private readonly TextBox _txtUser;
        private readonly TextBox _txtPassword;
        private readonly RadioButton _rbWindows;
        private readonly RadioButton _rbSql;
        private readonly NumericUpDown _numTimeout;
        private readonly CheckBox _chkEncrypt;
        private readonly CheckBox _chkTrust;

        private readonly Button _btnTest;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private StatusKind _statusKind = StatusKind.None;
        private string _statusDetail = string.Empty;
        private bool _languageSubscribed;
        private bool _busy;

        public ConnectionSettingsForm(bool firstRun = false)
        {
            _firstRun = firstRun;

            Text = L.T("conn.title");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = true;
            ClientSize = new Size(640, 690);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 76,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(20, 0, 20, 0)
            };

            _lblHeaderTitle = new Label
            {
                Text = L.T("conn.title"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };

            _btnLanguage = new RoundedButton
            {
                AutoSize = false,
                Width = 96,
                Height = 32,
                Text = L.T("main.switchToEnglish"),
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
            headerLayout.Controls.Add(_lblHeaderTitle, 0, 0);
            headerLayout.Controls.Add(_btnLanguage, 1, 0);
            header.Controls.Add(headerLayout);

            // ---------------- Body ----------------
            _lblServer = CreateFieldLabel();
            _lblHint = CreateHintLabel();
            _lblDatabase = CreateFieldLabel();
            _lblAuthentication = CreateFieldLabel();
            _lblUser = CreateFieldLabel();
            _lblPassword = CreateFieldLabel();
            _lblTimeout = CreateFieldLabel();
            _lblNote = CreateHintLabel();
            _lblStatus = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Height = 96,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _txtServer = new TextBox { Dock = DockStyle.Fill };
            _txtDatabase = new TextBox { Dock = DockStyle.Fill };
            _txtUser = new TextBox { Dock = DockStyle.Fill };
            _txtPassword = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };

            UiStyle.StyleTextBox(_txtServer);
            UiStyle.StyleTextBox(_txtDatabase);
            UiStyle.StyleTextBox(_txtUser);
            UiStyle.StyleTextBox(_txtPassword);

            _rbWindows = new RadioButton
            {
                Text = L.T("conn.windowsAuth"),
                Checked = true,
                AutoSize = true,
                Margin = new Padding(0, 6, 18, 6)
            };
            _rbSql = new RadioButton
            {
                Text = L.T("conn.sqlAuth"),
                AutoSize = true,
                Margin = new Padding(0, 6, 18, 6)
            };
            UiStyle.StyleTextBox(_rbWindows);
            UiStyle.StyleTextBox(_rbSql);
            _rbWindows.CheckedChanged += OnAuthenticationChanged;
            _rbSql.CheckedChanged += OnAuthenticationChanged;

            var authPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            authPanel.Controls.Add(_rbWindows);
            authPanel.Controls.Add(_rbSql);

            _numTimeout = new NumericUpDown
            {
                Minimum = 5,
                Maximum = 180,
                Value = 15,
                Width = 90,
                Anchor = AnchorStyles.Left
            };
            UiStyle.StyleTextBox(_numTimeout);

            _chkEncrypt = new CheckBox
            {
                Text = L.T("conn.encrypt"),
                Checked = true,
                AutoSize = true,
                Margin = new Padding(0, 4, 0, 4)
            };
            _chkTrust = new CheckBox
            {
                Text = L.T("conn.trustCert"),
                Checked = true,
                AutoSize = true,
                Margin = new Padding(0, 4, 0, 4)
            };
            UiStyle.StyleTextBox(_chkEncrypt);
            UiStyle.StyleTextBox(_chkTrust);

            var checkboxPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            checkboxPanel.Controls.Add(_chkEncrypt);
            checkboxPanel.Controls.Add(_chkTrust);

            _layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 0,
                BackColor = Color.Transparent,
                Padding = new Padding(0)
            };
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            _layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));

            AddRow(_lblServer, _txtServer);
            AddSpanRow(_lblHint);
            AddRow(_lblDatabase, _txtDatabase);
            AddRow(_lblAuthentication, authPanel);
            AddRow(_lblUser, _txtUser);
            AddRow(_lblPassword, _txtPassword);
            AddRow(_lblTimeout, _numTimeout);
            AddRow(new Label { Text = string.Empty, AutoSize = true }, checkboxPanel);
            AddSpanRow(_lblNote);
            AddSpanRow(_lblStatus);

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(24, 18, 24, 10),
                BackColor = UiStyle.White
            };
            body.Controls.Add(_layout);

            // ---------------- Footer ----------------
            _btnTest = new RoundedButton { Text = L.T("conn.test"), AutoSize = false, Width = 140, Height = 38 };
            _btnSave = new RoundedButton { Text = L.T("common.save"), AutoSize = false, Width = 110, Height = 38 };
            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), AutoSize = false, Width = 110, Height = 38, DialogResult = DialogResult.Cancel };

            UiStyle.StyleSecondaryButton(_btnTest);
            UiStyle.StylePrimaryButton(_btnSave);
            UiStyle.StyleSecondaryButton(_btnCancel);

            _btnTest.Click += OnTestClick;
            _btnSave.Click += OnSaveClick;

            var footerLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 4,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            footerLayout.Controls.Add(new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent }, 0, 0);
            footerLayout.Controls.Add(_btnTest, 1, 0);
            footerLayout.Controls.Add(_btnSave, 2, 0);
            footerLayout.Controls.Add(_btnCancel, 3, 0);

            var footer = new Panel
            {
                Dock = DockStyle.Bottom,
                Height = 72,
                Padding = new Padding(24, 14, 24, 14),
                BackColor = UiStyle.White
            };
            footer.Controls.Add(footerLayout);

            // ---------------- Assembly ----------------
            Controls.Add(body);
            Controls.Add(footer);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            LoadSettings();
            UpdateAuthenticationState();
            ApplyLanguage();
        }

        // ------------------------------------------------------------------
        //  Layout helpers
        // ------------------------------------------------------------------
        private static Label CreateFieldLabel()
        {
            var label = new Label
            {
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 18, 10),
                MinimumSize = new Size(150, 30)
            };
            UiStyle.StyleFieldLabel(label);
            return label;
        }

        private static Label CreateHintLabel()
        {
            var label = new Label
            {
                AutoSize = true,
                MaximumSize = new Size(560, 0),
                Margin = new Padding(0, 0, 0, 10)
            };
            UiStyle.StyleHintLabel(label);
            return label;
        }

        private void AddRow(Control label, Control field)
        {
            int row = _layout.RowCount;
            _layout.RowCount = row + 1;
            _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _layout.Controls.Add(label, 0, row);
            _layout.Controls.Add(field, 1, row);
        }

        private void AddSpanRow(Control control)
        {
            int row = _layout.RowCount;
            _layout.RowCount = row + 1;
            _layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _layout.Controls.Add(control, 0, row);
            _layout.SetColumnSpan(control, 2);
        }

        // ------------------------------------------------------------------
        //  Data
        // ------------------------------------------------------------------
        private void LoadSettings()
        {
            DatabaseSettings db = AppConfig.Current.Database;

            _txtServer.Text = string.IsNullOrWhiteSpace(db.Server) ? "." : db.Server;
            _txtDatabase.Text = string.IsNullOrWhiteSpace(db.Database) ? "ClinicDB" : db.Database;
            _rbWindows.Checked = db.IntegratedSecurity;
            _rbSql.Checked = !db.IntegratedSecurity;
            _txtUser.Text = db.UserName;
            _txtPassword.Text = db.Password;
            _chkEncrypt.Checked = db.Encrypt;
            _chkTrust.Checked = db.TrustServerCertificate;

            decimal timeout = db.ConnectTimeout > 0 ? db.ConnectTimeout : 15;
            if (timeout < _numTimeout.Minimum) timeout = _numTimeout.Minimum;
            if (timeout > _numTimeout.Maximum) timeout = _numTimeout.Maximum;
            _numTimeout.Value = timeout;
        }

        private bool TryReadSettings(out DatabaseSettings settings)
        {
            settings = new DatabaseSettings();

            string server = _txtServer.Text.Trim();
            string database = _txtDatabase.Text.Trim();

            if (server.Length == 0 || database.Length == 0)
            {
                ShowValidationMessage(L.T("conn.required"));
                if (server.Length == 0) _txtServer.Focus(); else _txtDatabase.Focus();
                return false;
            }

            bool integrated = _rbWindows.Checked;
            string userName = _txtUser.Text.Trim();

            if (!integrated && userName.Length == 0)
            {
                ShowValidationMessage(L.T("validation.required") + " " + L.T("conn.username"));
                _txtUser.Focus();
                return false;
            }

            settings.Server = server;
            settings.Database = database;
            settings.IntegratedSecurity = integrated;
            settings.UserName = userName;
            settings.Password = _txtPassword.Text;
            settings.Encrypt = _chkEncrypt.Checked;
            settings.TrustServerCertificate = _chkTrust.Checked;
            settings.ConnectTimeout = (int)_numTimeout.Value;

            return true;
        }

        private void ShowValidationMessage(string message)
        {
            MessageBox.Show(this, message, L.T("common.warning"), MessageBoxButtons.OK,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        private static MessageBoxOptions MessageOptions()
        {
            return L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0;
        }

        // ------------------------------------------------------------------
        //  Events
        // ------------------------------------------------------------------
        private void OnAuthenticationChanged(object? sender, EventArgs e)
        {
            UpdateAuthenticationState();
        }

        private void UpdateAuthenticationState()
        {
            bool sqlAuth = _rbSql.Checked;
            _txtUser.Enabled = sqlAuth;
            _txtPassword.Enabled = sqlAuth;
            _lblNote.Text = sqlAuth ? L.T("conn.sqlPasswordNote") : string.Empty;
            _lblNote.Visible = sqlAuth;
        }

        private async void OnTestClick(object? sender, EventArgs e)
        {
            if (_busy) return;
            if (!TryReadSettings(out DatabaseSettings settings)) return;

            SetBusy(true);
            SetStatus(StatusKind.Testing);

            try
            {
                string connectionString = AppConfig.BuildConnectionString(settings);
                DbConnectionTestResult result = await Db.TestConnectionAsync(connectionString);

                if (IsDisposed) return;

                if (result.Success)
                {
                    SetStatus(StatusKind.Success);
                    Logger.Info("Connection test succeeded against " + settings.Server + "/" + settings.Database + ".");
                }
                else
                {
                    SetStatus(StatusKind.Failure, result.Message);
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Unexpected error while testing the database connection.", ex);
                if (!IsDisposed) SetStatus(StatusKind.Failure, ex.Message);
            }
            finally
            {
                if (!IsDisposed) SetBusy(false);
            }
        }

        private void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;
            if (!TryReadSettings(out DatabaseSettings settings)) return;

            AppConfig.ApplyDatabaseSettings(settings);
            Db.Configure(AppConfig.ConnectionString);

            Logger.Info("Database connection settings saved: " +
                        settings.Server + "/" + settings.Database +
                        " (Windows auth: " + settings.IntegratedSecurity + ").");

            DialogResult = DialogResult.OK;
            Close();
        }

        private void OnLanguageClick(object? sender, EventArgs e)
        {
            L.SetLanguage(L.IsRtl ? Localization.English : Localization.Arabic);
        }

        private void SetBusy(bool busy)
        {
            _busy = busy;
            UseWaitCursor = busy;
            _btnTest.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;
            _btnLanguage.Enabled = !busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        private void SetStatus(StatusKind kind, string detail = "")
        {
            _statusKind = kind;
            _statusDetail = detail ?? string.Empty;
            RenderStatus();
        }

        private void RenderStatus()
        {
            switch (_statusKind)
            {
                case StatusKind.Testing:
                    _lblStatus.ForeColor = UiStyle.TextMuted;
                    _lblStatus.Text = L.T("conn.testing");
                    break;

                case StatusKind.Success:
                    _lblStatus.ForeColor = UiStyle.Success;
                    _lblStatus.Text = L.T("conn.testSuccess");
                    break;

                case StatusKind.Failure:
                    _lblStatus.ForeColor = UiStyle.Danger;
                    _lblStatus.Text = L.T("conn.testFailed", _statusDetail);
                    break;

                case StatusKind.Saved:
                    _lblStatus.ForeColor = UiStyle.Success;
                    _lblStatus.Text = L.T("conn.saved");
                    break;

                default:
                    _lblStatus.Text = string.Empty;
                    break;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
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
        }

        private void HandleLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => HandleLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* form is closing */ }
                return;
            }

            ApplyLanguage();
            Invalidate(true);
        }

        /// <summary>Refreshes every text of the form.</summary>
        private void ApplyLanguage()
        {
            Text = _firstRun ? L.T("conn.titleFirstRun") : L.T("conn.title");
            _lblHeaderTitle.Text = Text;

            _btnLanguage.Text = L.IsRtl ? L.T("main.switchToEnglish") : L.T("main.switchToArabic");

            _lblServer.Text = L.T("conn.server");
            _lblDatabase.Text = L.T("conn.database");
            _lblAuthentication.Text = L.T("conn.authentication");
            _lblUser.Text = L.T("conn.username");
            _lblPassword.Text = L.T("conn.password");
            _lblTimeout.Text = L.T("conn.timeout");
            _lblHint.Text = L.T("conn.hint");

            _rbWindows.Text = L.T("conn.windowsAuth");
            _rbSql.Text = L.T("conn.sqlAuth");
            _chkEncrypt.Text = L.T("conn.encrypt");
            _chkTrust.Text = L.T("conn.trustCert");

            _btnTest.Text = L.T("conn.test");
            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            UpdateAuthenticationState();
            RenderStatus();

            // Field labels are laid out with a minimum width: keep the alignment
            // direction consistent with the current language.
            ContentAlignment fieldAlignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblServer.TextAlign = fieldAlignment;
            _lblDatabase.TextAlign = fieldAlignment;
            _lblAuthentication.TextAlign = fieldAlignment;
            _lblUser.TextAlign = fieldAlignment;
            _lblPassword.TextAlign = fieldAlignment;
            _lblTimeout.TextAlign = fieldAlignment;
            _lblStatus.TextAlign = fieldAlignment;
            _lblHeaderTitle.TextAlign = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;

            Localization.ApplyRtl(this);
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
    }
}
