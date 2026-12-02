using System;
using System.Collections.Generic;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Add / edit a user account.
    ///
    /// The available roles and clinics depend on the logged-in user:
    ///  - SuperAdmin: every role and every clinic,
    ///  - Doctor: only "Receptionist" inside his own clinic.
    /// The final rules are enforced by <see cref="UserBLL"/>.
    /// </summary>
    public sealed class UserEditForm : Form
    {
        /// <summary>Combo-box entry for a role (localized display text).</summary>
        private sealed class RoleOption
        {
            public string Role { get; init; } = string.Empty;
            public string Display { get; init; } = string.Empty;
            public override string ToString() => Display;
        }

        private readonly User _user;
        private readonly bool _isNew;
        private readonly bool _lockRoleAndClinic;

        private readonly Label _lblTitle;
        private readonly Label _lblUsername;
        private readonly Label _lblFullName;
        private readonly Label _lblRole;
        private readonly Label _lblClinic;
        private readonly Label _lblPassword;
        private readonly Label _lblConfirm;
        private readonly Label _lblHint;
        private readonly Label _lblError;
        private readonly TextBox _txtUsername;
        private readonly TextBox _txtFullName;
        private readonly ComboBox _cboRole;
        private readonly ComboBox _cboClinic;
        private readonly TextBox _txtPassword;
        private readonly TextBox _txtConfirm;
        private readonly CheckBox _chkActive;
        private readonly Button _btnSave;
        private readonly Button _btnCancel;

        private bool _busy;
        private bool _loading;

        /// <summary>Creates the dialog. Pass null to add a new user.</summary>
        public UserEditForm(User? user)
        {
            _isNew = user == null || user.UserID <= 0;
            _user = user == null
                ? new User { IsActive = true, Role = UserRoles.Receptionist }
                : new User
                {
                    UserID = user.UserID,
                    ClinicID = user.ClinicID,
                    ClinicName = user.ClinicName,
                    Username = user.Username,
                    FullName = user.FullName,
                    Role = user.Role,
                    IsActive = user.IsActive,
                    FailedAttempts = user.FailedAttempts,
                    LockoutUntil = user.LockoutUntil,
                    CreatedDate = user.CreatedDate
                };

            // A Doctor may not change the role / clinic of a receptionist.
            _lockRoleAndClinic = Session.IsDoctor;

            Text = L.T(_isNew ? "users.add" : "users.edit");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;

            // The password rows are only used for a new account, so the dialog
            // is shorter when an existing account is edited.
            ClientSize = new Size(540, _isNew ? 640 : 510);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T(_isNew ? "users.add" : "users.edit"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblUsername = CreateFieldLabel();
            _lblFullName = CreateFieldLabel();
            _lblRole = CreateFieldLabel();
            _lblClinic = CreateFieldLabel();
            _lblPassword = CreateFieldLabel();
            _lblConfirm = CreateFieldLabel();

            _lblHint = new Label
            {
                Text = string.Empty,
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

            _txtUsername = new TextBox { Dock = DockStyle.Fill, MaxLength = UserBLL.MaxUsernameLength };
            _txtFullName = new TextBox { Dock = DockStyle.Fill, MaxLength = UserBLL.MaxFullNameLength };
            _txtPassword = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            _txtConfirm = new TextBox { Dock = DockStyle.Fill, UseSystemPasswordChar = true };
            UiStyle.StyleTextBox(_txtUsername);
            UiStyle.StyleTextBox(_txtFullName);
            UiStyle.StyleTextBox(_txtPassword);
            UiStyle.StyleTextBox(_txtConfirm);

            _cboRole = new ComboBox { Dock = DockStyle.Fill };
            _cboClinic = new ComboBox { Dock = DockStyle.Fill, DisplayMember = nameof(Clinic.ClinicName) };
            UiStyle.StyleTextBox(_cboRole);
            UiStyle.StyleTextBox(_cboClinic);
            _cboRole.SelectedIndexChanged += OnRoleChanged;

            _chkActive = new CheckBox
            {
                Text = L.T("users.isActive"),
                Checked = _user.IsActive,
                AutoSize = true,
                Margin = new Padding(0, 10, 0, 0)
            };
            UiStyle.StyleTextBox(_chkActive);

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
                RowCount = 14,
                Padding = new Padding(24, 16, 24, 16),
                BackColor = UiStyle.White
            };
            layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // username label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // username box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // full name label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // full name box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // role label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // role combo
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // clinic label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // clinic combo
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // password label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // password box
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // confirm label
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 38F));   // confirm box
            layout.RowStyles.Add(new RowStyle(SizeType.Absolute, 78F));   // active + hint + error
            layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // spacer

            // Editing an existing account: no password fields -> collapse their rows.
            if (!_isNew)
            {
                layout.RowStyles[8] = new RowStyle(SizeType.Absolute, 0F);   // password label
                layout.RowStyles[9] = new RowStyle(SizeType.Absolute, 0F);   // password box
                layout.RowStyles[10] = new RowStyle(SizeType.Absolute, 0F);  // confirm label
                layout.RowStyles[11] = new RowStyle(SizeType.Absolute, 0F);  // confirm box
            }

            layout.Controls.Add(_lblUsername, 0, 0);
            layout.Controls.Add(_txtUsername, 0, 1);
            layout.Controls.Add(_lblFullName, 0, 2);
            layout.Controls.Add(_txtFullName, 0, 3);
            layout.Controls.Add(_lblRole, 0, 4);
            layout.Controls.Add(_cboRole, 0, 5);
            layout.Controls.Add(_lblClinic, 0, 6);
            layout.Controls.Add(_cboClinic, 0, 7);
            layout.Controls.Add(_lblPassword, 0, 8);
            layout.Controls.Add(_txtPassword, 0, 9);
            layout.Controls.Add(_lblConfirm, 0, 10);
            layout.Controls.Add(_txtConfirm, 0, 11);

            var statePanel = new Panel { Dock = DockStyle.Fill, BackColor = Color.Transparent };
            _lblHint.Dock = DockStyle.Top;
            _lblHint.Height = 22;
            _lblError.Dock = DockStyle.Top;
            _lblError.Height = 22;
            _chkActive.Dock = DockStyle.Top;
            statePanel.Controls.Add(_lblError);
            statePanel.Controls.Add(_lblHint);
            statePanel.Controls.Add(_chkActive);
            layout.Controls.Add(statePanel, 0, 12);

            Controls.Add(layout);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnSave;
            CancelButton = _btnCancel;

            _txtUsername.Text = _user.Username;
            _txtFullName.Text = _user.FullName;

            // Password fields are only needed for a new account.
            _txtPassword.Visible = _isNew;
            _txtConfirm.Visible = _isNew;
            _lblPassword.Visible = _isNew;
            _lblConfirm.Visible = _isNew;
        }

        /// <summary>The saved user (available after a successful save).</summary>
        public User SavedUser => _user;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            await LoadLookupsAsync();

            _txtUsername.Focus();
        }

        private async System.Threading.Tasks.Task LoadLookupsAsync()
        {
            _loading = true;
            try
            {
                // Roles
                BuildRoleItems();

                // Clinics
                ServiceResult<List<Clinic>> clinics = await UserBLL.GetAssignableClinicsAsync();
                _cboClinic.Items.Clear();

                if (clinics.Success && clinics.Data != null)
                {
                    foreach (Clinic clinic in clinics.Data)
                        _cboClinic.Items.Add(clinic);
                }

                if (_cboClinic.Items.Count == 0)
                {
                    _cboClinic.Enabled = false;
                }
                else
                {
                    // Preselect the clinic of the edited user (or the first one).
                    int selectedId = _user.ClinicID ?? 0;
                    int index = 0;
                    for (int i = 0; i < _cboClinic.Items.Count; i++)
                    {
                        if (_cboClinic.Items[i] is Clinic c && c.ClinicID == selectedId)
                        {
                            index = i;
                            break;
                        }
                    }
                    _cboClinic.SelectedIndex = index;
                }

                _cboRole.Enabled = !_lockRoleAndClinic;
                _cboClinic.Enabled = !_lockRoleAndClinic && _cboClinic.Items.Count > 0;

                ApplySuperAdminRule();
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the user editor lookups.", ex);
                _lblError.Text = L.T("msg.dataLoadFailed");
            }
            finally
            {
                _loading = false;
            }
        }

        /// <summary>Fills the role combo with the roles the current user may assign.</summary>
        private void BuildRoleItems()
        {
            string previous = SelectedRole();
            _cboRole.Items.Clear();

            foreach (string role in UserBLL.GetAssignableRoles())
            {
                _cboRole.Items.Add(new RoleOption
                {
                    Role = role,
                    Display = L.T(UserRoles.ToDisplayKey(role))
                });
            }

            if (_cboRole.Items.Count == 0)
            {
                _cboRole.Enabled = false;
                return;
            }

            string wanted = string.IsNullOrEmpty(previous) ? _user.Role : previous;
            int index = 0;
            for (int i = 0; i < _cboRole.Items.Count; i++)
            {
                if (_cboRole.Items[i] is RoleOption option &&
                    string.Equals(option.Role, wanted, StringComparison.OrdinalIgnoreCase))
                {
                    index = i;
                    break;
                }
            }

            _cboRole.SelectedIndex = index;
        }

        private string SelectedRole()
        {
            return _cboRole.SelectedItem is RoleOption option ? option.Role : string.Empty;
        }

        private Clinic? SelectedClinic()
        {
            return _cboClinic.SelectedItem as Clinic;
        }

        private void OnRoleChanged(object? sender, EventArgs e)
        {
            if (_loading) return;
            ApplySuperAdminRule();
        }

        /// <summary>A SuperAdmin is never tied to a clinic.</summary>
        private void ApplySuperAdminRule()
        {
            bool isSuperAdmin = string.Equals(SelectedRole(), UserRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase);

            if (isSuperAdmin)
            {
                _cboClinic.SelectedIndex = -1;
                _cboClinic.Enabled = false;
                _lblHint.Text = L.T("users.superAdminNoClinic");
            }
            else
            {
                _cboClinic.Enabled = !_lockRoleAndClinic && _cboClinic.Items.Count > 0;

                if (_cboClinic.SelectedIndex < 0 && _cboClinic.Items.Count > 0)
                    _cboClinic.SelectedIndex = 0;

                _lblHint.Text = _isNew
                    ? L.T("users.passwordHint", PasswordHasher.MinimumPasswordLength)
                    : string.Empty;
            }
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        private async void OnSaveClick(object? sender, EventArgs e)
        {
            if (_busy) return;

            _lblError.Text = string.Empty;

            if (string.IsNullOrWhiteSpace(_txtUsername.Text))
            {
                _lblError.Text = L.T("users.validation.usernameRequired");
                _txtUsername.Focus();
                return;
            }

            if (string.IsNullOrWhiteSpace(_txtFullName.Text))
            {
                _lblError.Text = L.T("users.validation.fullNameRequired");
                _txtFullName.Focus();
                return;
            }

            string role = SelectedRole();
            if (string.IsNullOrWhiteSpace(role))
            {
                _lblError.Text = L.T("users.validation.roleRequired");
                _cboRole.Focus();
                return;
            }

            Clinic? clinic = SelectedClinic();
            bool isSuperAdmin = string.Equals(role, UserRoles.SuperAdmin, StringComparison.OrdinalIgnoreCase);

            if (!isSuperAdmin && clinic == null)
            {
                _lblError.Text = L.T("users.validation.clinicRequired");
                _cboClinic.Focus();
                return;
            }

            if (_isNew && string.IsNullOrEmpty(_txtPassword.Text))
            {
                _lblError.Text = L.T("login.required");
                _txtPassword.Focus();
                return;
            }

            if (_isNew && !string.Equals(_txtPassword.Text, _txtConfirm.Text, StringComparison.Ordinal))
            {
                _lblError.Text = L.T("users.passwordMismatch");
                _txtConfirm.Clear();
                _txtConfirm.Focus();
                return;
            }

            _user.Username = _txtUsername.Text;
            _user.FullName = _txtFullName.Text;
            _user.Role = role;
            _user.ClinicID = isSuperAdmin ? null : clinic?.ClinicID;
            _user.IsActive = _chkActive.Checked;

            SetBusy(true);
            try
            {
                ServiceResult result = _isNew
                    ? await UserBLL.CreateAsync(_user, _txtPassword.Text, _txtConfirm.Text)
                    : await UserBLL.UpdateAsync(_user);

                if (!result.Success)
                {
                    _lblError.Text = result.Message;
                    return;
                }

                // A new Doctor / SuperAdmin received a recovery key: show it once.
                if (_isNew && !string.IsNullOrEmpty(_user.IssuedRecoveryKey))
                {
                    string issuedKey = _user.IssuedRecoveryKey!;
                    _user.IssuedRecoveryKey = null;

                    using var keyForm = new RecoveryKeyForm(_user.DisplayName, issuedKey);
                    keyForm.ShowDialog(this);
                }

                DialogResult = DialogResult.OK;
                Close();
            }
            catch (Exception ex)
            {
                Logger.Error("Saving the user failed unexpectedly.", ex);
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
            _txtFullName.Enabled = !busy;
            _cboRole.Enabled = !busy && !_lockRoleAndClinic;
            _cboClinic.Enabled = !busy && !_lockRoleAndClinic && _cboClinic.Items.Count > 0;
            _txtPassword.Enabled = !busy;
            _txtConfirm.Enabled = !busy;
            _chkActive.Enabled = !busy;
            _btnSave.Enabled = !busy;
            _btnCancel.Enabled = !busy;

            UseWaitCursor = busy;
            Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
        }

        // ------------------------------------------------------------------
        //  Language
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T(_isNew ? "users.add" : "users.edit");
            _lblTitle.Text = Text;
            _lblUsername.Text = L.T("users.username");
            _lblFullName.Text = L.T("users.fullName");
            _lblRole.Text = L.T("users.role");
            _lblClinic.Text = L.T("users.clinic");
            _lblPassword.Text = L.T("users.password");
            _lblConfirm.Text = L.T("users.confirmPassword");
            _chkActive.Text = L.T("users.isActive");
            _btnSave.Text = L.T("common.save");
            _btnCancel.Text = L.T("common.cancel");

            if (string.IsNullOrEmpty(_lblHint.Text))
                _lblHint.Text = L.T("users.passwordHint", PasswordHasher.MinimumPasswordLength);

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblHint.TextAlign = alignment;
            _lblError.TextAlign = alignment;

            // Rebuild the role items so the display names follow the language.
            if (_cboRole.Items.Count > 0)
            {
                bool previousLoading = _loading;
                _loading = true;
                try { BuildRoleItems(); }
                finally { _loading = previousLoading; }
            }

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
