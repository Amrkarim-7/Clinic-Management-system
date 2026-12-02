using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Backup and restore screen (SuperAdmin only).
    ///
    ///  - shows the configured backup folder and the backup files it contains,
    ///  - "Backup Now" creates a timestamped .bak file through SQL Server,
    ///  - "Restore" opens <see cref="RestoreDatabaseForm"/> (warning + explicit
    ///    confirmation) and then replaces the database; the application is closed
    ///    afterwards so every user reconnects to the restored data.
    ///
    /// Every rule and every SQL statement lives in
    /// <see cref="BackupBLL"/> / <see cref="ClinicManagement.DAL.BackupDAL"/>;
    /// the screen only displays localized messages.
    /// </summary>
    public sealed class BackupControl : BaseUserControl
    {
        private readonly Label _lblTitle;
        private readonly Label _lblFolderCaption;
        private readonly Label _lblFolder;
        private readonly Label _lblHint;
        private readonly Label _lblStatus;
        private readonly Button _btnBackup;
        private readonly Button _btnRestore;
        private readonly Button _btnChangeFolder;
        private readonly Button _btnOpenFolder;
        private readonly Button _btnRefresh;
        private readonly DataGridView _grid;

        private readonly DataGridViewTextBoxColumn _colFileName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colCreated = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colSize = new DataGridViewTextBoxColumn();

        private List<BackupFileInfo> _files = new List<BackupFileInfo>();
        private bool _loading;
        private bool _busy;

        public BackupControl()
        {
            _lblTitle = new Label
            {
                AutoSize = true,
                Font = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                Anchor = AnchorStyles.Left,
                Margin = new Padding(0, 0, 0, 8)
            };

            _lblFolderCaption = new Label { AutoSize = true, Margin = new Padding(0, 10, 8, 0) };
            UiStyle.StyleFieldLabel(_lblFolderCaption);

            _lblFolder = new Label
            {
                AutoSize = false,
                Height = 28,
                Width = 520,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 8, 12, 0)
            };

            _btnChangeFolder = new RoundedButton { Text = L.T("settings.folderBrowse"), Width = 160 };
            UiStyle.StyleSecondaryButton(_btnChangeFolder);
            _btnChangeFolder.Click += OnChangeFolderClick;

            _btnOpenFolder = new RoundedButton { Text = L.T("backup.openFolder"), Width = 130 };
            UiStyle.StyleSecondaryButton(_btnOpenFolder);
            _btnOpenFolder.Click += OnOpenFolderClick;

            var folderRow = UiStyle.CreateToolbar();
            folderRow.Margin = new Padding(0, 0, 0, 4);
            folderRow.Controls.Add(_lblFolderCaption);
            folderRow.Controls.Add(_lblFolder);
            folderRow.Controls.Add(_btnChangeFolder);
            folderRow.Controls.Add(_btnOpenFolder);

            _btnBackup = new RoundedButton { Text = L.T("backup.backupNow"), Width = 170 };
            UiStyle.StylePrimaryButton(_btnBackup);
            _btnBackup.Click += OnBackupClick;

            _btnRestore = new RoundedButton { Text = L.T("backup.restore"), Width = 190 };
            UiStyle.StyleDangerButton(_btnRestore);
            _btnRestore.Click += OnRestoreClick;

            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await RunSafeAsync(LoadFilesAsync);

            var actionRow = UiStyle.CreateToolbar();
            actionRow.Margin = new Padding(0, 0, 0, 6);
            actionRow.Controls.Add(_btnBackup);
            actionRow.Controls.Add(_btnRestore);
            actionRow.Controls.Add(_btnRefresh);

            _lblHint = new Label { AutoSize = false, Dock = DockStyle.Top, Height = 40 };
            UiStyle.StyleHintLabel(_lblHint);
            _lblHint.AutoSize = false;

            _lblStatus = new Label
            {
                AutoSize = true,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                Margin = new Padding(4, 12, 0, 0)
            };

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colFileName, "FileName", 60);
            ConfigureColumn(_colCreated, "Created", 25);
            ConfigureColumn(_colSize, "SizeBytes", 15);
            UiStyle.CenterGridColumn(_colCreated);
            UiStyle.AlignNumberColumn(_colSize);

            _grid.Columns.AddRange(_colFileName, _colCreated, _colSize);
            _grid.CellFormatting += OnGridCellFormatting;
            _grid.CellDoubleClick += OnGridCellDoubleClick;
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            var footerRow = UiStyle.CreateToolbar();
            footerRow.Margin = new Padding(0, 8, 0, 0);
            footerRow.Controls.Add(_lblStatus);

            // ---------------- Layout ----------------
            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 6,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // title
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // folder row
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // actions
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // hint
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F)); // grid
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));      // status

            root.Controls.Add(_lblTitle, 0, 0);
            root.Controls.Add(folderRow, 0, 1);
            root.Controls.Add(actionRow, 0, 2);
            root.Controls.Add(_lblHint, 0, 3);
            root.Controls.Add(_grid, 0, 4);
            root.Controls.Add(footerRow, 0, 5);

            Controls.Add(root);
        }

        /// <summary>Localization key of the screen title.</summary>
        public override string TitleKey => "backup.title";

        private bool CanBackup => Can(Permission.BackupRestore);

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override async void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            if (!CanBackup)
            {
                DenyAccess();
                UpdateButtons();
                return;
            }

            await RunSafeAsync(LoadFilesAsync);
        }

        // ------------------------------------------------------------------
        //  Data
        // ------------------------------------------------------------------
        private async System.Threading.Tasks.Task LoadFilesAsync()
        {
            if (_loading) return;

            _loading = true;
            UpdateButtons();
            try
            {
                string folder = BackupBLL.GetBackupFolder();
                _lblFolder.Text = folder;

                List<BackupFileInfo> files = await BackupBLL.GetBackupFilesAsync(folder);
                if (IsDisposed || Disposing) return;

                _files = files;
                _grid.DataSource = _files;

                _lblStatus.Text = _files.Count == 0
                    ? L.T("backup.noFiles")
                    : L.T("grid.rowsCount", _files.Count);
            }
            finally
            {
                _loading = false;
                UpdateButtons();
            }
        }

        private BackupFileInfo? SelectedFile()
        {
            return _grid.CurrentRow?.DataBoundItem as BackupFileInfo;
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private async void OnBackupClick(object? sender, EventArgs e)
        {
            if (!CanBackup)
            {
                DenyAccess();
                return;
            }

            if (_busy) return;

            _busy = true;
            UpdateButtons();
            SetBusy(true);
            try
            {
                ServiceResult<string> result = await BackupBLL.CreateBackupAsync(_lblFolder.Text);

                if (!result.Success)
                {
                    ShowError(result.Message);
                    return;
                }

                if (IsDisposed || Disposing) return;

                await LoadFilesAsync();
                ShowSuccess(L.T("backup.success") + Environment.NewLine + result.Data);
            }
            catch (Exception ex)
            {
                ShowUnexpectedError(ex);
            }
            finally
            {
                _busy = false;
                SetBusy(false);
                UpdateButtons();
            }
        }

        private async void OnRestoreClick(object? sender, EventArgs e)
        {
            if (!CanBackup)
            {
                DenyAccess();
                return;
            }

            BackupFileInfo? file = SelectedFile();
            if (file == null)
            {
                ShowWarning(L.T("grid.selectRow"));
                return;
            }

            if (!File.Exists(file.FullPath))
            {
                ShowWarning(L.T("backup.fileMissing"));
                await RunSafeAsync(LoadFilesAsync);
                return;
            }

            using var dialog = new RestoreDatabaseForm(file);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            _busy = true;
            UpdateButtons();
            SetBusy(true);
            try
            {
                ServiceResult result = await BackupBLL.RestoreAsync(file.FullPath);

                if (!result.Success)
                {
                    ShowError(result.Message);
                    return;
                }

                // The data was replaced: close the shell so every user reconnects.
                ShowSuccess(result.Message);
                Application.Exit();
            }
            catch (Exception ex)
            {
                ShowUnexpectedError(ex);
            }
            finally
            {
                _busy = false;
                SetBusy(false);
                UpdateButtons();
            }
        }

        private async void OnChangeFolderClick(object? sender, EventArgs e)
        {
            if (!CanBackup)
            {
                DenyAccess();
                return;
            }

            using var dialog = new FolderBrowserDialog
            {
                Description = L.T("backup.folder"),
                UseDescriptionForTitle = true,
                ShowNewFolderButton = true,
                SelectedPath = Directory.Exists(_lblFolder.Text) ? _lblFolder.Text : string.Empty
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            ServiceResult result = BackupBLL.SetBackupFolder(dialog.SelectedPath);
            if (!result.Success)
            {
                ShowWarning(result.Message);
                return;
            }

            await RunSafeAsync(LoadFilesAsync);
            ShowSuccess(result.Message);
        }

        private void OnOpenFolderClick(object? sender, EventArgs e)
        {
            string folder = _lblFolder.Text;

            try
            {
                if (!Directory.Exists(folder))
                {
                    ShowWarning(L.T("settings.invalidFolder"));
                    return;
                }

                Process.Start(new ProcessStartInfo
                {
                    FileName = folder,
                    UseShellExecute = true
                });
            }
            catch (Exception ex)
            {
                Logger.Error("Could not open the backup folder.", ex);
                ShowError(L.T("files.openFailed"));
            }
        }

        private void OnGridCellDoubleClick(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0) return;
            OnRestoreClick(sender, EventArgs.Empty);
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
            if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;
            if (_grid.Rows[e.RowIndex].DataBoundItem is not BackupFileInfo file) return;

            if (e.ColumnIndex == _colCreated.Index)
            {
                e.Value = Localization.FormatDateTime(file.Created);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colSize.Index)
            {
                e.Value = BackupBLL.FormatSize(file.SizeBytes);
                e.FormattingApplied = true;
            }
        }

        private void UpdateButtons()
        {
            bool allowed = CanBackup && !_loading && !_busy;

            _btnBackup.Enabled = allowed;
            _btnChangeFolder.Enabled = allowed;
            _btnOpenFolder.Enabled = allowed;
            _btnRefresh.Enabled = allowed;
            _btnRestore.Enabled = allowed && SelectedFile() != null;

            _btnBackup.Visible = CanBackup;
            _btnRestore.Visible = CanBackup;
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T("backup.title");
            _lblFolderCaption.Text = L.T("backup.folder");
            _btnChangeFolder.Text = L.T("settings.folderBrowse");
            _btnOpenFolder.Text = L.T("backup.openFolder");
            _btnBackup.Text = L.T("backup.backupNow");
            _btnRestore.Text = L.T("backup.restore");
            _btnRefresh.Text = L.T("common.refresh");

            _lblHint.Text = L.T("settings.backupHint") + " " + L.T("backup.serverPathHint");

            _colFileName.HeaderText = L.T("backup.fileName");
            _colCreated.HeaderText = L.T("backup.createdColumn");
            _colSize.HeaderText = L.T("backup.sizeColumn");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblFolder.TextAlign = alignment;
            _lblHint.TextAlign = alignment;

            _lblStatus.Text = _files.Count == 0
                ? L.T("backup.noFiles")
                : L.T("grid.rowsCount", _files.Count);

            _lblFolder.Text = BackupBLL.GetBackupFolder();

            UpdateButtons();
            _grid.Refresh();
        }
    }
}
