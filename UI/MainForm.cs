using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Application shell.
    ///
    /// Layout:
    ///  - maroon header: application title, user name + role + clinic,
    ///    language toggle and logout,
    ///  - side navigation (left in English, right in Arabic) built from
    ///    <see cref="PermissionService"/> so every role only sees its modules,
    ///  - panelContainer (Dock = Fill) that hosts the selected UserControl.
    ///
    /// Logout closes the shell; <see cref="LogoutRequested"/> tells the
    /// application loop in Program to show the login window again.
    /// </summary>
    public sealed class MainForm : Form
    {
        private const int NavWidth = 250;   // wider nav for icon+text comfort

        private readonly Panel _panelContainer;
        private readonly Panel _navPanel;
        private readonly FlowLayoutPanel _navButtonsPanel;
        private readonly Label _lblNavTitle;
        private readonly Label _lblTitle;
        private readonly Label _lblUser;
        private readonly Label _lblRoleClinic;
        private readonly Button _btnLanguage;
        private readonly Button _btnLogout;

        private readonly Dictionary<AppModule, Button> _navButtons = new Dictionary<AppModule, Button>();

        // One-shot guard: the automatic backup on exit runs at most once.
        private bool _autoBackupDone;

        private AppModule? _currentModule;
        private bool _languageSubscribed;

        public MainForm()
        {
            Text = L.T("main.title");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.Background;
            StartPosition = FormStartPosition.CenterScreen;
            WindowState = FormWindowState.Maximized;
            MinimumSize = new Size(1100, 700);
            KeyPreview = true;

            // ---------------- Header ----------------
            _lblTitle = new Label
            {
                Text = L.T("app.title"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };

            _lblUser = new Label
            {
                Text = string.Empty,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.White,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 2, 0, 0)
            };

            _lblRoleClinic = new Label
            {
                Text = string.Empty,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.HeaderTextMuted,
                AutoSize = true,
                TextAlign = ContentAlignment.MiddleRight,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 0, 0, 2)
            };

            var userPanel = new TableLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = Color.Transparent,
                Margin = new Padding(12, 0, 12, 0)
            };
            userPanel.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            userPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            userPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            userPanel.Controls.Add(_lblUser, 0, 0);
            userPanel.Controls.Add(_lblRoleClinic, 0, 1);

            _btnLanguage = new RoundedButton
            {
                Text = L.T("main.switchToEnglish"),
                AutoSize = false,
                Width = 96,
                Height = 32,
                Font = UiStyle.SmallFont,
                Cursor = Cursors.Hand,
                Margin = new Padding(4, 0, 4, 0),
                CornerRadius = 8,
                Role = ButtonVisualRole.Secondary
            };
            _btnLanguage.Click += OnLanguageClick;

            _btnLogout = new RoundedButton
            {
                Text = L.T("common.logout"),
                AutoSize = false,
                Width = 100,
                Height = 32,
                Font = UiStyle.SmallFont,
                Cursor = Cursors.Hand,
                Margin = new Padding(4, 0, 0, 0),
                CornerRadius = 8,
                Role = ButtonVisualRole.Primary
            };
            _btnLogout.Click += OnLogoutClick;

            var headerButtons = new FlowLayoutPanel
            {
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false,
                Anchor = AnchorStyles.None,
                BackColor = Color.Transparent,
                Margin = new Padding(0)
            };
            headerButtons.Controls.Add(_btnLanguage);
            headerButtons.Controls.Add(_btnLogout);

            var headerLayout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 1,
                BackColor = Color.Transparent
            };
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerLayout.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            headerLayout.Controls.Add(_lblTitle, 0, 0);
            headerLayout.Controls.Add(userPanel, 1, 0);
            headerLayout.Controls.Add(headerButtons, 2, 0);

            var header = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiStyle.HeaderBackground,
                Padding = new Padding(20, 0, 20, 0),
                Margin = new Padding(0)
            };
            header.Controls.Add(headerLayout);

            // ---------------- Side navigation ----------------
            _lblNavTitle = new Label
            {
                Text = L.T("main.menu"),
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 46,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = UiStyle.MaroonDark,
                Padding = new Padding(16, 0, 16, 0)
            };

            _navButtonsPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.TopDown,
                WrapContents = false,
                AutoScroll = true,
                BackColor = UiStyle.MaroonDark,
                Padding = new Padding(0, 6, 0, 6),
                Margin = new Padding(0)
            };

            _navPanel = new Panel
            {
                Dock = DockStyle.Left,
                Width = NavWidth,
                BackColor = UiStyle.MaroonDark,
                Margin = new Padding(0)
            };
            _navPanel.Controls.Add(_navButtonsPanel);
            _navPanel.Controls.Add(_lblNavTitle);

            // ---------------- Content container ----------------
            _panelContainer = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiStyle.Background,
                Padding = new Padding(16),
                Margin = new Padding(0)
            };

            var content = new Panel
            {
                Dock = DockStyle.Fill,
                BackColor = UiStyle.Background,
                Margin = new Padding(0)
            };
            // Fill control first, then the docked navigation takes its space.
            content.Controls.Add(_panelContainer);
            content.Controls.Add(_navPanel);

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 2,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 64F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.Controls.Add(header, 0, 0);
            root.Controls.Add(content, 0, 1);

            Controls.Add(root);

            BuildNavigation();
        }

        /// <summary>
        /// True when the user logged out; Program then shows the login window
        /// again instead of exiting.
        /// </summary>
        public bool LogoutRequested { get; private set; }

        /// <summary>Currently displayed module (null before the first navigation).</summary>
        public AppModule? CurrentModule => _currentModule;

        // ------------------------------------------------------------------
        //  Navigation
        // ------------------------------------------------------------------
        /// <summary>Builds the side-navigation buttons for the current role.</summary>
        private void BuildNavigation()
        {
            _navButtonsPanel.SuspendLayout();
            try
            {
                foreach (Control existing in _navButtonsPanel.Controls.Cast<Control>().ToArray())
                {
                    _navButtonsPanel.Controls.Remove(existing);
                    existing.Dispose();
                }

                _navButtons.Clear();

                IReadOnlyList<AppModule> modules = PermissionService.GetCurrentUserModules();

                AppModule? prevGroup = null;

                // FlowLayoutPanel with TopDown keeps the insertion order.
                foreach (AppModule module in modules)
                {
                    // Insert a thin separator between logical groups.
                    AppModule? group = NavGroup(module);
                    if (prevGroup.HasValue && group != prevGroup)
                    {
                        var separator = new Panel
                        {
                            Height    = 1,
                            Width     = NavWidth - 24,
                            BackColor = System.Drawing.Color.FromArgb(60, 255, 255, 255),
                            Margin    = new Padding(12, 4, 12, 4)
                        };
                        _navButtonsPanel.Controls.Add(separator);
                    }
                    prevGroup = group;

                    string glyph = ModuleGlyph(module);
                    string label = L.T(PermissionService.GetModuleTitleKey(module));

                    var button = new RoundedButton
                    {
                        Text     = label,
                        Tag      = module,
                        AutoSize = false,
                        Width    = NavWidth - 12,
                        Height   = 52,                            // 52 px touch target
                        Margin   = new Padding(6, 2, 6, 2),
                        Font     = UiStyle.DefaultFont
                    };

                    UiStyle.StyleNavButton(button);
                    button.Dock      = DockStyle.None;

                    // Render the MDL2 glyph as a GDI+ bitmap so it always
                    // displays correctly regardless of the button's text font.
                    if (!string.IsNullOrEmpty(glyph))
                    {
                        // Dispose any previous image to avoid a GDI handle leak.
                        button.Image?.Dispose();
                        button.Image              = UiStyle.RenderGlyphBitmap(glyph, 20, UiStyle.CurrentTheme.NavText);
                        button.ImageAlign         = ContentAlignment.MiddleLeft;
                        button.TextImageRelation  = TextImageRelation.ImageBeforeText;
                        // In RTL (Arabic) the image logically stays on the left of the text
                        // even though the panel is docked right; WinForms mirrors it correctly.
                    }

                    button.TextAlign = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
                    button.Padding   = L.IsRtl ? new Padding(0, 0, 10, 0) : new Padding(10, 0, 0, 0);
                    button.Click    += OnNavButtonClick;

                    _navButtonsPanel.Controls.Add(button);
                    _navButtons[module] = button;
                }
            }
            finally
            {
                _navButtonsPanel.ResumeLayout(true);
            }
        }

        // ------------------------------------------------------------------
        //  Module-to-glyph mapping (Segoe MDL2 Assets Unicode characters)
        //  Chosen for legibility at 11 pt alongside Arabic/Latin text.
        // ------------------------------------------------------------------
        private static string ModuleGlyph(AppModule module) => module switch
        {
            AppModule.Dashboard    => "\uE80F",   // Home
            AppModule.Patients     => "\uE77B",   // People
            AppModule.Appointments => "\uE787",   // Calendar
            AppModule.DailyQueue   => "\uE7C1",   // List
            AppModule.Billing      => "\uE719",   // Money / Payment
            AppModule.Prescriptions=> "\uEBE8",   // Medical (pills)
            AppModule.Medicines    => "\uEBE8",   // Pills
            AppModule.PatientFiles => "\uE7C3",   // Folder open
            AppModule.Expenses     => "\uE7EF",   // Bank
            AppModule.Reports      => "\uE9D2",   // Chart
            AppModule.Clinics      => "\uE731",   // Building
            AppModule.Users        => "\uE716",   // People add
            AppModule.Settings     => "\uE713",   // Settings gear
            AppModule.AuditLog     => "\uE838",   // History / Shield
            AppModule.Backup       => "\uE896",   // Save / Backup
            _                      => string.Empty
        };

        // Returns a logical group identifier so we can draw separators between groups.
        private static AppModule? NavGroup(AppModule module) => module switch
        {
            AppModule.Dashboard                            => AppModule.Dashboard,
            AppModule.Patients or AppModule.Appointments
            or AppModule.DailyQueue or AppModule.Billing   => AppModule.Patients,
            AppModule.Prescriptions or AppModule.Medicines
            or AppModule.PatientFiles                      => AppModule.Prescriptions,
            AppModule.Expenses or AppModule.Reports        => AppModule.Expenses,
            AppModule.Clinics or AppModule.Users           => AppModule.Clinics,
            AppModule.Settings or AppModule.AuditLog
            or AppModule.Backup                            => AppModule.Settings,
            _                                              => null
        };

        /// <summary>Highlights the selected navigation button.</summary>
        private void UpdateNavSelection()
        {
            foreach (KeyValuePair<AppModule, Button> pair in _navButtons)
            {
                bool selected = _currentModule.HasValue && pair.Key == _currentModule.Value;

                // Keep the base font; only the IsSelected fill/border changes.
                pair.Value.Font = selected ? UiStyle.BoldFont : UiStyle.DefaultFont;

                if (pair.Value is RoundedButton rounded)
                    rounded.IsSelected = selected;

                pair.Value.Invalidate();
            }
        }

        /// <summary>Opens a module (permission checked) and loads its screen.</summary>
        public void ShowModule(AppModule module)
        {
            if (!PermissionService.CanAccessModule(Session.Role, module))
            {
                MessageBox.Show(this, L.T("main.noPermission"), L.T("common.warning"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning,
                    MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);
                return;
            }

            _currentModule = module;
            ShowModule(ModuleFactory.Create(module));
            UpdateNavSelection();
        }

        /// <summary>Replaces the content of panelContainer with the given screen.</summary>
        public void ShowModule(Control control)
        {
            if (control == null) return;

            _panelContainer.SuspendLayout();
            try
            {
                foreach (Control existing in _panelContainer.Controls.Cast<Control>().ToArray())
                {
                    _panelContainer.Controls.Remove(existing);
                    existing.Dispose();
                }

                control.Dock = DockStyle.Fill;
                _panelContainer.Controls.Add(control);
            }
            finally
            {
                _panelContainer.ResumeLayout(true);
            }
        }

        private void OnNavButtonClick(object? sender, EventArgs e)
        {
            if (sender is Button button && button.Tag is AppModule module)
                ShowModule(module);
        }

        // ------------------------------------------------------------------
        //  Events
        // ------------------------------------------------------------------
        private void OnLanguageClick(object? sender, EventArgs e)
        {
            L.SetLanguage(L.IsRtl ? Localization.English : Localization.Arabic);
        }

        private async void OnLogoutClick(object? sender, EventArgs e)
        {
            if (!ConfirmLogout()) return;

            try
            {
                await AuthBLL.LogoutAsync();
            }
            catch (Exception ex)
            {
                Logger.Error("Logout failed unexpectedly.", ex);
                Session.SignOut();
            }

            LogoutRequested = true;
            Close();
        }

        private bool ConfirmLogout()
        {
            MessageBoxOptions options = L.IsRtl
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;

            return MessageBox.Show(this, L.T("main.logoutConfirm"), L.T("main.logoutTitle"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2, options) == DialogResult.Yes;
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!Session.IsAuthenticated)
            {
                // A session is mandatory: without one the shell cannot work.
                Logger.Warn("MainForm opened without an authenticated session; closing.");
                Close();
                return;
            }

            if (!_languageSubscribed)
            {
                Localization.LanguageChanged += HandleLanguageChanged;
                _languageSubscribed = true;
            }

            ApplyLanguage();

            // Open the first module the role is allowed to see.
            if (!_currentModule.HasValue)
            {
                IReadOnlyList<AppModule> modules = PermissionService.GetCurrentUserModules();
                if (modules.Count > 0)
                    ShowModule(modules[0]);
                else
                    ShowModule(new PlaceholderControl("main.placeholderTitle", "main.noPermission"));
            }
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

        private void ApplyLanguage()
        {
            Text = L.T("main.title");
            _lblTitle.Text = L.T("app.title");
            _lblNavTitle.Text = L.T("main.menu");
            _btnLanguage.Text = L.IsRtl ? L.T("main.switchToEnglish") : L.T("main.switchToArabic");
            _btnLogout.Text = L.T("common.logout");

            _lblUser.Text = Session.IsAuthenticated ? Session.DisplayName : L.T("common.welcome");
            _lblRoleClinic.Text = BuildRoleClinicCaption();

            ContentAlignment titleAlignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            ContentAlignment userAlignment = L.IsRtl ? ContentAlignment.MiddleLeft : ContentAlignment.MiddleRight;
            _lblTitle.TextAlign = titleAlignment;
            _lblUser.TextAlign = userAlignment;
            _lblRoleClinic.TextAlign = userAlignment;
            _lblNavTitle.TextAlign = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblNavTitle.Padding = L.IsRtl ? new Padding(0, 0, 16, 0) : new Padding(16, 0, 0, 0);

            // Side navigation moves to the right in Arabic.
            _navPanel.Dock = L.IsRtl ? DockStyle.Right : DockStyle.Left;

            // Module titles must follow the language.
            BuildNavigation();
            UpdateNavSelection();

            Localization.ApplyRtl(this);
        }

        private static string BuildRoleClinicCaption()
        {
            if (!Session.IsAuthenticated)
                return string.Empty;

            string role = L.T(Models.UserRoles.ToDisplayKey(Session.Role));

            if (string.IsNullOrWhiteSpace(Session.ClinicName))
                return role;

            return role + "  |  " + Session.ClinicName;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            // ------------------------------------------------------------
            // Automatic backup on exit (configured in the settings).
            // Runs once, before the session is signed out. The close is
            // cancelled, the modal splash performs the backup, and the
            // shell is closed again afterwards.
            // ------------------------------------------------------------
            if (!_autoBackupDone && !LogoutRequested && e.CloseReason == CloseReason.UserClosing
                && AppConfig.Current.Application.AutoBackupOnExit)
            {
                _autoBackupDone = true;
                e.Cancel = true;

                try
                {
                    BackupProgressForm.Run(this);
                }
                catch (Exception ex)
                {
                    // The backup must never block the exit.
                    Logger.Error("The automatic backup on exit failed.", ex);
                }

                // Close again on the next message-loop iteration so this
                // closing event can finish first.
                BeginInvoke(new Action(Close));
                return;
            }

            base.OnFormClosing(e);

            // Closing the window without logging out still ends the session.
            if (!LogoutRequested && Session.IsAuthenticated)
                Session.SignOut();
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
