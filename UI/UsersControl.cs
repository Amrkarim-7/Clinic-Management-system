using System;
using System.Collections.Generic;
using System.Drawing;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Users administration screen.
    ///
    ///  - SuperAdmin: every account of every clinic, all roles.
    ///  - Doctor: only the Receptionists of his own clinic.
    ///
    /// The list comes from <see cref="UserBLL.GetAllAsync"/> (no SQL paging); it
    /// is chunked in memory by the shared <see cref="GridBehavior{T}"/> so the
    /// screen uses the same infinite scroll as the other modules without
    /// changing the BLL.
    ///
    /// All rules (who may edit whom, password policy, last-SuperAdmin
    /// protection) are enforced by <see cref="UserBLL"/>.
    /// </summary>
    public sealed class UsersControl : BaseUserControl
    {
        /// <summary>Role filter entry ("All" has an empty Role value).</summary>
        private sealed class RoleFilterOption
        {
            public string Role { get; init; } = string.Empty;
            public string Display { get; init; } = string.Empty;
            public override string ToString() => Display;
        }

        /// <summary>Clinic filter entry ("All" has a null ClinicID).</summary>
        private sealed class ClinicFilterOption
        {
            public int? ClinicID { get; init; }
            public string Display { get; init; } = string.Empty;
            public override string ToString() => Display;
        }

        private readonly Label _lblTitle;
        private readonly TextBox _txtSearch;
        private readonly ComboBox _cboRoleFilter;
        private readonly ComboBox _cboClinicFilter;
        private readonly Button _btnAdd;
        private readonly Button _btnEdit;
        private readonly Button _btnResetPassword;
        private readonly Button _btnToggle;
        private readonly Button _btnUnlock;
        private readonly Button _btnRefresh;
        private readonly Label _lblCount;
        private readonly Label _lblLoadingMore;
        private readonly DataGridView _grid;

        private readonly DataGridViewTextBoxColumn _colFullName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colUsername = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colRole = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colClinic = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colActive = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colFailed = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colLockout = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colCreated = new DataGridViewTextBoxColumn();

        private readonly GridBehavior<User> _behavior;

        /// <summary>Debounce timer of the as-you-type search (350 ms).</summary>
        private readonly System.Windows.Forms.Timer _searchTimer;

        private bool _loadingFilters;

        public UsersControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            _txtSearch = new TextBox { Width = 250, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_txtSearch);
            _txtSearch.TextChanged += OnSearchTextChanged;
            _txtSearch.KeyDown += OnSearchKeyDown;

            _cboRoleFilter = new ComboBox { Width = 170, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_cboRoleFilter);
            _cboRoleFilter.SelectedIndexChanged += async (_, _) => await RunSafeAsync(LoadDataAsync);

            _cboClinicFilter = new ComboBox { Width = 200, Margin = new Padding(0, 6, 8, 0) };
            UiStyle.StyleTextBox(_cboClinicFilter);
            _cboClinicFilter.SelectedIndexChanged += async (_, _) => await RunSafeAsync(LoadDataAsync);

            _btnAdd = new RoundedButton { Text = L.T("users.add"), Width = 120 };
            UiStyle.StylePrimaryButton(_btnAdd);
            _btnAdd.Click += OnAddClick;

            _btnEdit = new RoundedButton { Text = L.T("users.edit"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnEdit);
            _btnEdit.Click += OnEditClick;

            _btnResetPassword = new RoundedButton { Text = L.T("users.resetPassword"), Width = 150 };
            UiStyle.StyleSecondaryButton(_btnResetPassword);
            _btnResetPassword.Click += OnResetPasswordClick;

            _btnToggle = new RoundedButton { Text = L.T("users.deactivate"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnToggle);
            _btnToggle.Click += OnToggleClick;

            _btnUnlock = new RoundedButton { Text = L.T("users.unlock"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnUnlock);
            _btnUnlock.Click += OnUnlockClick;

            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 110 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadDataAsync);

            _lblCount = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(12, 12, 0, 0)
            };

            var filterRow = UiStyle.CreateToolbar();
            filterRow.Margin = new Padding(0, 0, 0, 6);
            filterRow.Controls.Add(_txtSearch);
            filterRow.Controls.Add(_cboRoleFilter);
            filterRow.Controls.Add(_cboClinicFilter);
            filterRow.Controls.Add(_lblCount);

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 8);
            actionRow.Controls.Add(_btnAdd);
            actionRow.Controls.Add(_btnEdit);
            actionRow.Controls.Add(_btnResetPassword);
            actionRow.Controls.Add(_btnToggle);
            actionRow.Controls.Add(_btnUnlock);
            actionRow.Controls.Add(_btnRefresh);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colFullName, "FullName", 17);
            ConfigureColumn(_colUsername, "Username", 12);
            ConfigureColumn(_colRole, "Role", 14);
            ConfigureColumn(_colClinic, "ClinicName", 15);
            ConfigureColumn(_colActive, "IsActive", 8);
            ConfigureColumn(_colFailed, "FailedAttempts", 9);
            ConfigureColumn(_colLockout, "LockoutUntil", 11);
            ConfigureColumn(_colCreated, "CreatedDate", 12);

            UiStyle.CenterGridColumn(_colRole);
            UiStyle.CenterGridColumn(_colActive);
            UiStyle.CenterGridColumn(_colFailed);
            UiStyle.CenterGridColumn(_colLockout);
            UiStyle.CenterGridColumn(_colCreated);

            _grid.Columns.AddRange(
                _colFullName, _colUsername, _colRole, _colClinic,
                _colActive, _colFailed, _colLockout, _colCreated);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            _lblLoadingMore = new Label
            {
                AutoSize = true,
                Visible = false,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(4, 10, 0, 0)
            };

            var footerRow = UiStyle.CreateToolbar();
            footerRow.Margin = new Padding(0, 6, 0, 0);
            footerRow.Controls.Add(_lblLoadingMore);

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(filterRow, 0, 1);
            root.Controls.Add(actionRow, 0, 2);
            root.Controls.Add(_grid, 0, 3);
            root.Controls.Add(footerRow, 0, 4);

            Controls.Add(root);

            // The BLL returns the whole (small) user list; the shared behaviour
            // chunks it in memory, 50 rows at a time.
            _behavior = new GridBehavior<User>(
                _grid,
                LoadAllUsersAsync,
                user => user.UserID,
                ShowWarning,
                UpdateButtons,
                ShowUnexpectedError);

            _behavior.FirstPageLoaded += (_, _) =>
            {
                UpdateCountLabel();
                UpdateButtons();
            };
            _behavior.LoadingStateChanged += (_, _) => SetLoadingMore(_behavior.IsLoadingMore);

            // Debounced as-you-type search (350 ms after the last keystroke).
            _searchTimer = new System.Windows.Forms.Timer { Interval = 350 };
            _searchTimer.Tick += OnSearchTimerTick;
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "users.title";

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            _btnAdd.Enabled = CanManageAny();
            _cboClinicFilter.Visible = Session.IsSuperAdmin;

            await RunSafeAsync(LoadFiltersAsync);
            await RunSafeAsync(LoadDataAsync);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _searchTimer.Stop();
                _searchTimer.Dispose();
            }

            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------
        //  Filters
        // ------------------------------------------------------------------
        private async Task LoadFiltersAsync()
        {
            _loadingFilters = true;
            try
            {
                // Roles
                _cboRoleFilter.Items.Clear();
                _cboRoleFilter.Items.Add(new RoleFilterOption
                {
                    Role = string.Empty,
                    Display = L.T("common.all")
                });

                foreach (string role in UserBLL.GetAssignableRoles())
                {
                    _cboRoleFilter.Items.Add(new RoleFilterOption
                    {
                        Role = role,
                        Display = L.T(UserRoles.ToDisplayKey(role))
                    });
                }

                _cboRoleFilter.SelectedIndex = 0;

                // Clinics (SuperAdmin only)
                _cboClinicFilter.Items.Clear();
                if (Session.IsSuperAdmin)
                {
                    _cboClinicFilter.Items.Add(new ClinicFilterOption
                    {
                        ClinicID = null,
                        Display = L.T("common.all")
                    });

                    ServiceResult<List<Clinic>> clinics = await UserBLL.GetAssignableClinicsAsync();
                    if (clinics.Success && clinics.Data != null)
                    {
                        foreach (Clinic clinic in clinics.Data)
                        {
                            _cboClinicFilter.Items.Add(new ClinicFilterOption
                            {
                                ClinicID = clinic.ClinicID,
                                Display = clinic.ClinicName
                            });
                        }
                    }

                    _cboClinicFilter.SelectedIndex = 0;
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the user filters.", ex);
                ShowWarning(L.T("msg.dataLoadFailed"));
            }
            finally
            {
                _loadingFilters = false;
            }
        }

        // ------------------------------------------------------------------
        //  Data
        // ------------------------------------------------------------------
        private async Task<ServiceResult<List<User>>> LoadAllUsersAsync()
        {
            string? role = (_cboRoleFilter.SelectedItem as RoleFilterOption)?.Role;
            int? clinicId = Session.IsSuperAdmin
                ? (_cboClinicFilter.SelectedItem as ClinicFilterOption)?.ClinicID
                : Session.ClinicID;

            return await UserBLL.GetAllAsync(clinicId, role, _txtSearch.Text);
        }

        private async Task LoadDataAsync()
        {
            if (_loadingFilters) return;
            await _behavior.ReloadAsync();
        }

        private void UpdateCountLabel()
        {
            _lblCount.Text = _behavior.TotalCount <= 0
                ? L.T("users.noUsers")
                : L.T("grid.rowsCount", _behavior.TotalCount);
        }

        private void SetLoadingMore(bool loading)
        {
            _lblLoadingMore.Text = loading ? L.T("grid.loadingMore") : string.Empty;
            _lblLoadingMore.Visible = loading;
        }

        private User? SelectedUser()
        {
            return _behavior.SelectedItem;
        }

        private bool CanManage(User? user)
        {
            return user != null && PermissionService.CurrentUserCanManageUser(user);
        }

        private bool CanManageAny()
        {
            return Session.IsSuperAdmin
                ? Can(Permission.UsersManage)
                : Can(Permission.UsersManageReceptionists);
        }

        private void UpdateButtons()
        {
            User? user = SelectedUser();
            bool manageable = CanManage(user);
            bool canManageAny = CanManageAny();

            _btnAdd.Enabled = canManageAny;
            _btnEdit.Enabled = manageable;
            _btnResetPassword.Enabled = manageable;
            _btnToggle.Enabled = manageable;
            _btnUnlock.Enabled = manageable && user != null && (user.IsLockedOut || user.FailedAttempts > 0);

            _btnToggle.Text = user != null && user.IsActive
                ? L.T("users.deactivate")
                : L.T("users.activate");
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private async void OnAddClick(object? sender, EventArgs e)
        {
            if (!CanManageAny())
            {
                DenyAccess();
                return;
            }

            using var form = new UserEditForm(null);
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                await RunSafeAsync(LoadDataAsync, L.T("users.saved"));
            }
        }

        private async void OnEditClick(object? sender, EventArgs e)
        {
            User? user = SelectedUser();
            if (user == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!CanManage(user))
            {
                ShowWarning(L.T("users.cannotManage"));
                return;
            }

            using var form = new UserEditForm(user);
            if (form.ShowDialog(this) == DialogResult.OK)
            {
                await RunSafeAsync(LoadDataAsync, L.T("users.saved"));
            }
        }

        private async void OnResetPasswordClick(object? sender, EventArgs e)
        {
            User? user = SelectedUser();
            if (user == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!CanManage(user))
            {
                ShowWarning(L.T("users.cannotManage"));
                return;
            }

            using var form = new PasswordPromptForm(user.UserID, user.DisplayName);
            if (form.ShowDialog(this) == DialogResult.OK)
                await RunSafeAsync(LoadDataAsync);
        }

        private async void OnToggleClick(object? sender, EventArgs e)
        {
            User? user = SelectedUser();
            if (user == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!CanManage(user))
            {
                ShowWarning(L.T("users.cannotManage"));
                return;
            }

            bool activate = !user.IsActive;

            if (!activate && !Confirm(L.T("users.deactivateConfirm")))
                return;

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await UserBLL.SetActiveAsync(user.UserID, activate);
                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(result.Message);
                await LoadDataAsync();
            });
        }

        private async void OnUnlockClick(object? sender, EventArgs e)
        {
            User? user = SelectedUser();
            if (user == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!CanManage(user))
            {
                ShowWarning(L.T("users.cannotManage"));
                return;
            }

            await RunSafeAsync(async () =>
            {
                ServiceResult result = await UserBLL.UnlockAsync(user.UserID);
                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                ShowSuccess(result.Message);
                await LoadDataAsync();
            });
        }

        private async void OnSearchKeyDown(object? sender, KeyEventArgs e)
        {
            if (e.KeyCode != Keys.Enter) return;

            e.SuppressKeyPress = true;
            _searchTimer.Stop();
            await RunSafeAsync(LoadDataAsync);
        }

        /// <summary>Restarts the 350 ms debounce on every keystroke.</summary>
        private void OnSearchTextChanged(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            _searchTimer.Start();
        }

        private async void OnSearchTimerTick(object? sender, EventArgs e)
        {
            _searchTimer.Stop();
            await RunSafeAsync(LoadDataAsync);
        }

        private void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            OnEditClick(sender, EventArgs.Empty);
        }

        // ------------------------------------------------------------------
        //  Grid helpers
        // ------------------------------------------------------------------
        private static void ConfigureColumn(DataGridViewTextBoxColumn column, string property, int fillWeight)
        {
            column.DataPropertyName = property;
            column.Name = property;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.FillWeight = fillWeight;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.ReadOnly = true;
        }

        private void OnGridCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.Value == null) return;

            if (e.ColumnIndex == _colRole.Index && e.Value is string role)
            {
                e.Value = L.T(UserRoles.ToDisplayKey(role));
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colActive.Index && e.Value is bool active)
            {
                e.Value = L.T(active ? "common.active" : "common.inactive");
                e.FormattingApplied = true;
                if (e.CellStyle != null)
                    e.CellStyle.ForeColor = active ? UiStyle.Success : UiStyle.TextMuted;
                return;
            }

            if (e.ColumnIndex == _colLockout.Index && e.Value is DateTime lockout)
            {
                e.Value = lockout > DateTime.Now
                    ? L.T("users.locked") + " (" + Localization.FormatDateTime(lockout) + ")"
                    : string.Empty;
                e.FormattingApplied = true;
                return;
            }

            if (e.ColumnIndex == _colCreated.Index && e.Value is DateTime created)
            {
                // Date only: the grid column is too narrow for the full timestamp.
                e.Value = Localization.FormatDate(created);
                e.FormattingApplied = true;
            }
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("users.title");
            _txtSearch.PlaceholderText = L.T("users.searchPlaceholder");
            _btnAdd.Text = L.T("users.add");
            _btnEdit.Text = L.T("users.edit");
            _btnResetPassword.Text = L.T("users.resetPassword");
            _btnUnlock.Text = L.T("users.unlock");
            _btnRefresh.Text = L.T("common.refresh");

            _colFullName.HeaderText = L.T("users.fullName");
            _colUsername.HeaderText = L.T("users.colUsername");
            _colRole.HeaderText = L.T("users.role");
            _colClinic.HeaderText = L.T("users.colClinic");
            _colActive.HeaderText = L.T("users.colActive");
            _colFailed.HeaderText = L.T("users.colFailed");
            _colLockout.HeaderText = L.T("users.colLockout");
            _colCreated.HeaderText = L.T("users.colCreated");

            if (_lblLoadingMore.Visible)
                _lblLoadingMore.Text = L.T("grid.loadingMore");

            UpdateCountLabel();

            // Rebuild the filter display texts (keep the selection).
            if (_cboRoleFilter.Items.Count > 0)
            {
                int roleIndex = Math.Max(0, _cboRoleFilter.SelectedIndex);
                _loadingFilters = true;
                try
                {
                    _cboRoleFilter.Items.Clear();
                    _cboRoleFilter.Items.Add(new RoleFilterOption
                    {
                        Role = string.Empty,
                        Display = L.T("common.all")
                    });

                    foreach (string role in UserBLL.GetAssignableRoles())
                    {
                        _cboRoleFilter.Items.Add(new RoleFilterOption
                        {
                            Role = role,
                            Display = L.T(UserRoles.ToDisplayKey(role))
                        });
                    }

                    if (roleIndex < _cboRoleFilter.Items.Count)
                        _cboRoleFilter.SelectedIndex = roleIndex;

                    int clinicIndex = Math.Max(0, _cboClinicFilter.SelectedIndex);
                    if (_cboClinicFilter.Items.Count > 0 &&
                        _cboClinicFilter.Items[0] is ClinicFilterOption)
                    {
                        _cboClinicFilter.Items[0] = new ClinicFilterOption
                        {
                            ClinicID = null,
                            Display = L.T("common.all")
                        };

                        if (clinicIndex < _cboClinicFilter.Items.Count)
                            _cboClinicFilter.SelectedIndex = clinicIndex;
                    }
                }
                finally
                {
                    _loadingFilters = false;
                }
            }

            UpdateButtons();
            _grid.Refresh();
        }
    }
}
