using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Reusable "files of one patient" panel.
    ///
    /// Used by the Patient Files module and by the Files tab of the patient
    /// profile. The files are stored inside the database (VARBINARY(MAX)); this
    /// panel uploads, previews (image viewer / default PDF application),
    /// exports (Save As) and deletes them. All rules live in
    /// <see cref="PatientFileBLL"/>.
    /// </summary>
    public sealed class PatientFilesPanel : UserControl
    {
        private readonly Label _lblStatus;

        private readonly Button _btnUpload;
        private readonly Button _btnOpen;
        private readonly Button _btnSaveAs;
        private readonly Button _btnDelete;
        private readonly Button _btnRefresh;

        private readonly DataGridView _grid;

        private readonly DataGridViewTextBoxColumn _colDate = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colName = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colType = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colDescription = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colSize = new DataGridViewTextBoxColumn();
        private readonly DataGridViewTextBoxColumn _colUploadedBy = new DataGridViewTextBoxColumn();

        /// <summary>
        /// A file selected before the patient exists (new patient dialog). The
        /// bytes are kept in memory and uploaded right after the patient is saved.
        /// The property names match the grid columns.
        /// </summary>
        public sealed class PendingFile
        {
            public string SourcePath { get; init; } = string.Empty;
            public byte[] Data { get; init; } = Array.Empty<byte>();
            public string FileName { get; init; } = string.Empty;
            public string? FileType { get; init; }
            public string? Description { get; init; }
            public DateTime UploadDate { get; init; } = DateTime.Now;
            public string? UploadedByName { get; init; }
            public long FileSizeBytes => Data.LongLength;
        }

        private readonly List<PendingFile> _pendingFiles = new();

        private Patient? _patient;
        private bool _pendingMode;
        private string _pendingPatientName = string.Empty;
        private bool _busy;
        private bool _languageSubscribed;

        public PatientFilesPanel()
        {
            Dock = DockStyle.Fill;
            Font = UiStyle.DefaultFont;
            BackColor = UiStyle.Background;

            // ---------------- Toolbar ----------------
            _btnUpload = new RoundedButton { Text = L.T("files.upload"), Width = 130, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StylePrimaryButton(_btnUpload);
            _btnUpload.Click += async (_, _) => await UploadAsync();

            _btnOpen = new RoundedButton { Text = L.T("files.open"), Width = 100, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleSecondaryButton(_btnOpen);
            _btnOpen.Click += async (_, _) => await OpenSelectedAsync();

            _btnSaveAs = new RoundedButton { Text = L.T("files.saveAs"), Width = 120, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleSecondaryButton(_btnSaveAs);
            _btnSaveAs.Click += async (_, _) => await ExportSelectedAsync();

            _btnDelete = new RoundedButton { Text = L.T("files.delete"), Width = 100, Margin = new Padding(0, 4, 8, 0) };
            UiStyle.StyleSecondaryButton(_btnDelete);
            _btnDelete.Click += async (_, _) => await DeleteSelectedAsync();

            _btnRefresh = new RoundedButton { Text = L.T("common.refresh"), Width = 100, Margin = new Padding(0, 4, 0, 0) };
            UiStyle.StyleSecondaryButton(_btnRefresh);
            _btnRefresh.Click += async (_, _) => await ReloadAsync();

            var toolbar = UiStyle.CreateToolbar();
            toolbar.Margin = new Padding(0, 0, 0, 4);
            toolbar.Controls.Add(_btnUpload);
            toolbar.Controls.Add(_btnOpen);
            toolbar.Controls.Add(_btnSaveAs);
            toolbar.Controls.Add(_btnDelete);
            toolbar.Controls.Add(_btnRefresh);

            // ---------------- Grid ----------------
            _grid = new DataGridView
            {
                Dock = DockStyle.Fill,
                AutoGenerateColumns = false,
                Margin = new Padding(0)
            };
            UiStyle.StyleGrid(_grid);

            ConfigureColumn(_colDate, "UploadDate", 14);
            ConfigureColumn(_colName, "FileName", 28);
            ConfigureColumn(_colType, "FileType", 9);
            ConfigureColumn(_colDescription, "Description", 27);
            ConfigureColumn(_colSize, "FileSizeBytes", 10);
            ConfigureColumn(_colUploadedBy, "UploadedByName", 12);
            UiStyle.CenterGridColumn(_colDate);
            UiStyle.CenterGridColumn(_colType);
            UiStyle.CenterGridColumn(_colSize);

            _grid.Columns.AddRange(_colDate, _colName, _colType, _colDescription, _colSize, _colUploadedBy);
            _grid.CellFormatting += OnCellFormatting;
            _grid.CellDoubleClick += async (_, e) =>
            {
                if (e.RowIndex >= 0) await OpenSelectedAsync();
            };
            _grid.SelectionChanged += (_, _) => UpdateButtons();

            // ---------------- Status ----------------
            _lblStatus = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Bottom,
                Height = 26,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Padding = new Padding(2, 0, 0, 0)
            };

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 3,
                BackColor = UiStyle.Background
            };
            root.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 26F));

            root.Controls.Add(toolbar, 0, 0);
            root.Controls.Add(_grid, 0, 1);
            root.Controls.Add(_lblStatus, 0, 2);

            Controls.Add(root);

            ApplyTexts();
            UpdateButtons();

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        // ------------------------------------------------------------------
        //  Public API
        // ------------------------------------------------------------------
        /// <summary>Binds the panel to a patient (null clears it).</summary>
        public void SetPatient(Patient? patient)
        {
            // Leaving the "new patient" mode discards any pending selection.
            _pendingMode = false;
            _pendingFiles.Clear();
            _patient = patient;
            _btnUpload.Text = L.T("files.upload");

            UpdateStatusText();
            UpdateButtons();

            if (patient != null && PermissionService.CurrentUserCan(Permission.PatientFilesView))
                _ = ReloadAsync();
            else
                _grid.DataSource = new List<PatientFile>();
        }

        /// <summary>
        /// Starts the "new patient" mode: no patient exists yet, so the selected
        /// files are validated and kept in memory until <see cref="SavePendingAsync"/>
        /// is called with the PatientID returned by the insert.
        /// </summary>
        public void BeginPendingMode(string? patientName)
        {
            _pendingMode = true;
            _pendingPatientName = patientName ?? string.Empty;
            _patient = null;
            _pendingFiles.Clear();
            _grid.DataSource = new List<PendingFile>();
            _btnUpload.Text = L.T("files.addFile");

            UpdateStatusText();
            UpdateButtons();
        }

        /// <summary>Updates the name used by the upload dialog while the patient is new.</summary>
        public void SetPendingPatientName(string? patientName)
        {
            _pendingPatientName = patientName ?? string.Empty;
        }

        /// <summary>True when at least one file is waiting for the patient to be saved.</summary>
        public bool HasPendingFiles => _pendingFiles.Count > 0;

        /// <summary>
        /// Uploads every pending file to <paramref name="patientId"/> (called by
        /// the add / edit patient dialog right after a successful insert).
        /// Successful files leave the pending list; the result reports a partial
        /// failure when at least one file could not be stored.
        /// </summary>
        public async Task<ServiceResult> SavePendingAsync(int patientId)
        {
            if (!_pendingMode || _pendingFiles.Count == 0)
                return ServiceResult.Ok();

            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
                return ServiceResult.FailKey("msg.noPermission");

            if (patientId <= 0)
                return ServiceResult.FailKey("prescriptions.validation.patientRequired");

            int saved = 0;
            string firstError = string.Empty;

            foreach (PendingFile pending in new List<PendingFile>(_pendingFiles))
            {
                ServiceResult<PatientFile> result = await PatientFileBLL
                    .UploadBytesAsync(patientId, pending.FileName, pending.Description, pending.Data);

                if (result.Success)
                {
                    saved++;
                    _pendingFiles.Remove(pending);
                }
                else if (string.IsNullOrEmpty(firstError))
                {
                    firstError = result.Message;
                }
            }

            _grid.DataSource = new List<PendingFile>(_pendingFiles);
            UpdateStatusText();
            UpdateButtons();

            if (_pendingFiles.Count == 0)
                return ServiceResult.Ok(saved == 0 ? null : L.T("files.pendingSaved", saved));

            return ServiceResult.Fail(L.T("files.pendingPartial", _pendingFiles.Count, firstError));
        }

        /// <summary>Reloads the metadata of the bound patient.</summary>
        public async Task ReloadAsync()
        {
            if (_pendingMode)
            {
                RefreshPendingGrid();
                return;
            }

            if (_patient == null || _busy) return;

            _busy = true;
            SetButtonsEnabled(false);

            try
            {
                ServiceResult<List<PatientFile>> result =
                    await PatientFileBLL.GetFilesAsync(_patient.PatientID);

                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                List<PatientFile> files = result.Data ?? new List<PatientFile>();
                _grid.DataSource = files;
                _lblStatus.Text = files.Count == 0
                    ? L.T("files.noFiles")
                    : L.T("files.countLabel", files.Count, FormatSize(TotalSize(files)));
            }
            catch (Exception ex)
            {
                Logger.Error("Loading the patient files failed.", ex);
                ShowWarning(L.T("msg.dataLoadFailed"));
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
                UpdateButtons();
            }
        }

        /// <summary>Re-applies the localized texts (also used by the parent screens).</summary>
        public void ApplyTexts()
        {
            _btnUpload.Text = _pendingMode ? L.T("files.addFile") : L.T("files.upload");
            _btnOpen.Text = L.T("files.open");
            _btnSaveAs.Text = L.T("files.saveAs");
            _btnDelete.Text = L.T("files.delete");
            _btnRefresh.Text = L.T("common.refresh");

            _colDate.HeaderText = L.T("files.uploadDate");
            _colName.HeaderText = L.T("files.fileName");
            _colType.HeaderText = L.T("files.fileType");
            _colDescription.HeaderText = L.T("files.description");
            _colSize.HeaderText = L.T("files.size");
            _colUploadedBy.HeaderText = L.T("files.uploadedBy");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _lblStatus.TextAlign = alignment;

            UpdateStatusText();

            _grid.Refresh();
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private async Task UploadAsync()
        {
            if (_pendingMode)
            {
                await AddPendingFileAsync();
                return;
            }

            if (_patient == null)
            {
                ShowWarning(L.T("files.selectPatient"));
                return;
            }

            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
            {
                ShowWarning(L.T("msg.noPermission"));
                return;
            }

            using var dialog = new PatientFileUploadForm(_patient);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            _busy = true;
            SetButtonsEnabled(false);

            try
            {
                ServiceResult<PatientFile> uploaded = await PatientFileBLL.UploadAsync(
                    _patient.PatientID, dialog.SelectedPath, dialog.Description);

                if (!uploaded.Success)
                {
                    ShowWarning(uploaded.Message);
                    return;
                }

                await ReloadAsync();
                ShowSuccess(uploaded.Message);

                // Select the new file in the grid.
                if (uploaded.Data != null)
                {
                    foreach (DataGridViewRow row in _grid.Rows)
                    {
                        if (row.DataBoundItem is PatientFile file && file.FileID == uploaded.Data.FileID)
                        {
                            row.Selected = true;
                            _grid.CurrentCell = row.Cells[0];
                            break;
                        }
                    }
                }
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
                UpdateButtons();
            }
        }

        /// <summary>
        /// New-patient mode: validates one file and keeps its bytes in memory.
        /// Nothing is written to the database until the patient is saved.
        /// </summary>
        private async Task AddPendingFileAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
            {
                ShowWarning(L.T("msg.noPermission"));
                return;
            }

            var placeholder = new Patient
            {
                FullName = string.IsNullOrWhiteSpace(_pendingPatientName)
                    ? L.T("patients.add")
                    : _pendingPatientName
            };

            using var dialog = new PatientFileUploadForm(placeholder);
            if (dialog.ShowDialog(this) != DialogResult.OK) return;
            if (string.IsNullOrWhiteSpace(dialog.SelectedPath)) return;

            _busy = true;
            SetButtonsEnabled(false);

            try
            {
                var info = new FileInfo(dialog.SelectedPath);
                string extension = PatientFileBLL.NormalizeExtension(info.Name);

                ServiceResult validation = PatientFileBLL.ValidateSizeAndExtension(extension, info.Length);
                if (!validation.Success)
                {
                    ShowWarning(validation.Message);
                    return;
                }

                byte[] data = await File.ReadAllBytesAsync(dialog.SelectedPath);

                // The file may have changed between the size check and the read.
                validation = PatientFileBLL.ValidateSizeAndExtension(extension, data.LongLength);
                if (!validation.Success)
                {
                    ShowWarning(validation.Message);
                    return;
                }

                if (!PatientFileBLL.LooksLikeExpectedContent(extension, data))
                {
                    ShowWarning(L.T("files.invalidType"));
                    return;
                }

                _pendingFiles.Add(new PendingFile
                {
                    SourcePath = dialog.SelectedPath,
                    Data = data,
                    FileName = info.Name,
                    FileType = extension.TrimStart('.'),
                    Description = dialog.Description,
                    UploadDate = DateTime.Now,
                    UploadedByName = Session.CurrentUser?.FullName
                });

                RefreshPendingGrid();
            }
            catch (IOException ex)
            {
                Logger.Error("Could not read the file selected for the new patient.", ex);
                ShowWarning(L.T("files.readFailed"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not add a pending patient file.", ex);
                ShowWarning(L.T("msg.operationFailed"));
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
                UpdateButtons();
            }
        }

        private async Task OpenSelectedAsync()
        {
            if (Selected() is not PatientFile selected) return;

            ServiceResult<PatientFile> result = await PatientFileBLL.GetFileAsync(selected.FileID);

            if (!result.Success || result.Data == null)
            {
                ShowWarning(result.Message);
                return;
            }

            try
            {
                if (PatientFileBLL.IsImage(result.Data.FileType))
                {
                    using var viewer = new FileViewerForm(result.Data);
                    viewer.ShowDialog(this);
                    return;
                }

                // PDF: written to a temporary file and handed to the default viewer.
                string path = WriteTemporaryCopy(result.Data);

                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error("Could not open patient file " + selected.FileID + ".", ex);
                ShowWarning(L.T("files.openFailed"));
            }
        }

        private async Task ExportSelectedAsync()
        {
            if (Selected() is not PatientFile selected) return;

            using var dialog = new SaveFileDialog
            {
                Title = L.T("files.saveAs"),
                FileName = selected.FileName,
                Filter = L.T("files.saveFilter"),
                OverwritePrompt = true,
                AddExtension = true
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            ServiceResult result = await PatientFileBLL.ExportAsync(selected.FileID, dialog.FileName);

            if (!result.Success)
            {
                ShowWarning(result.Message);
                return;
            }

            ShowSuccess(result.Message);
        }

        private async Task DeleteSelectedAsync()
        {
            if (_pendingMode)
            {
                if (_grid.CurrentRow?.DataBoundItem is not PendingFile pending) return;

                if (!Confirm(L.T("files.removePendingConfirm", pending.FileName))) return;

                _pendingFiles.Remove(pending);
                RefreshPendingGrid();
                return;
            }

            if (Selected() is not PatientFile selected) return;

            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
            {
                ShowWarning(L.T("msg.noPermission"));
                return;
            }

            string question = L.T("files.deleteConfirmName", selected.FileName);
            if (!Confirm(question)) return;

            _busy = true;
            SetButtonsEnabled(false);

            try
            {
                ServiceResult result = await PatientFileBLL.DeleteAsync(selected.FileID);

                if (!result.Success)
                {
                    ShowWarning(result.Message);
                    return;
                }

                await ReloadAsync();
                ShowSuccess(result.Message);
            }
            finally
            {
                _busy = false;
                SetButtonsEnabled(true);
                UpdateButtons();
            }
        }

        // ------------------------------------------------------------------
        //  Grid / state
        // ------------------------------------------------------------------
        private PatientFile? Selected()
        {
            if (_grid.CurrentRow?.DataBoundItem is PatientFile file) return file;

            ShowWarning(L.T("grid.selectRow"));
            return null;
        }

        private void OnCellFormatting(object? sender, DataGridViewCellFormattingEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex >= _grid.Rows.Count) return;

            object? item = _grid.Rows[e.RowIndex].DataBoundItem;
            if (item is not PatientFile && item is not PendingFile) return;

            DateTime uploadDate = item is PatientFile file ? file.UploadDate : ((PendingFile)item).UploadDate;
            long sizeBytes = item is PatientFile stored ? stored.FileSizeBytes : ((PendingFile)item).FileSizeBytes;

            if (e.ColumnIndex == _colDate.Index)
            {
                e.Value = Localization.FormatDateTime(uploadDate);
                e.FormattingApplied = true;
            }
            else if (e.ColumnIndex == _colSize.Index)
            {
                e.Value = FormatSize(sizeBytes);
                e.FormattingApplied = true;
            }
        }

        private void SetButtonsEnabled(bool enabled)
        {
            _grid.Enabled = enabled;
            _btnRefresh.Enabled = enabled;
            _btnUpload.Enabled = enabled;
            _btnOpen.Enabled = enabled;
            _btnSaveAs.Enabled = enabled;
            _btnDelete.Enabled = enabled;
        }

        private void UpdateButtons()
        {
            bool canView = PermissionService.CurrentUserCan(Permission.PatientFilesView);
            bool canManage = PermissionService.CurrentUserCan(Permission.PatientFilesManage);
            bool hasPatient = _patient != null;
            bool hasRow = _grid.CurrentRow?.DataBoundItem is PatientFile;
            bool hasPendingRow = _grid.CurrentRow?.DataBoundItem is PendingFile;

            if (_pendingMode)
            {
                _btnUpload.Enabled = canManage;
                _btnOpen.Enabled = false;
                _btnSaveAs.Enabled = false;
                _btnDelete.Enabled = canManage && hasPendingRow;
                _btnRefresh.Enabled = true;
            }
            else
            {
                _btnUpload.Enabled = hasPatient && canManage;
                _btnOpen.Enabled = hasPatient && canView && hasRow;
                _btnSaveAs.Enabled = hasPatient && canView && hasRow;
                _btnDelete.Enabled = hasPatient && canManage && hasRow;
                _btnRefresh.Enabled = hasPatient && canView;
            }

            _grid.ReadOnly = true;
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Status line of the current mode (pending / patient / empty).</summary>
        private void UpdateStatusText()
        {
            if (_pendingMode)
            {
                _lblStatus.Text = _pendingFiles.Count == 0
                    ? L.T("files.pendingListHint")
                    : L.T("files.pendingCount", _pendingFiles.Count);
                return;
            }

            if (_patient == null)
                _lblStatus.Text = L.T("files.selectPatient");
            else
                _lblStatus.Text = L.T("files.uploadHint", _patient.FullName);
        }

        /// <summary>Rebinds the pending files (nothing is in the database yet).</summary>
        private void RefreshPendingGrid()
        {
            _grid.DataSource = new List<PendingFile>(_pendingFiles);
            _btnUpload.Text = L.T("files.addFile");
            UpdateStatusText();
            UpdateButtons();
        }

        /// <summary>Total size of the listed files.</summary>
        private static long TotalSize(IReadOnlyList<PatientFile> files)
        {
            long total = 0;
            foreach (PatientFile file in files)
                total += file.FileSizeBytes;

            return total;
        }

        /// <summary>"512 bytes" / "84.2 KB" / "1.4 MB".</summary>
        public static string FormatSize(long bytes)
        {
            if (bytes < 1024) return bytes.ToString(Localization.FormatCulture) + " B";
            if (bytes < 1024L * 1024L)
                return (bytes / 1024d).ToString("0.0", Localization.FormatCulture) + " KB";

            return (bytes / (1024d * 1024d)).ToString("0.0", Localization.FormatCulture) + " MB";
        }

        /// <summary>Writes the content to %TEMP%\ClinicMS\PatientFiles and returns the path.</summary>
        private static string WriteTemporaryCopy(PatientFile file)
        {
            string folder = Path.Combine(Path.GetTempPath(), "ClinicMS", "PatientFiles");

            if (!Directory.Exists(folder))
                Directory.CreateDirectory(folder);

            string safeName = string.Concat(
                file.FileID.ToString(CultureInfo.InvariantCulture),
                "_",
                Path.GetFileName(file.FileName));

            string path = Path.Combine(folder, safeName);

            File.WriteAllBytes(path, file.FileData ?? Array.Empty<byte>());
            return path;
        }

        private void ShowWarning(string message)
        {
            if (IsDisposed || Disposing) return;

            MessageBox.Show(this, message, L.T("common.warning"), MessageBoxButtons.OK,
                MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        private void ShowSuccess(string message)
        {
            if (IsDisposed || Disposing || string.IsNullOrWhiteSpace(message)) return;

            MessageBox.Show(this, message, L.T("common.info"), MessageBoxButtons.OK,
                MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        private static bool ConfirmStatic(IWin32Window owner, string message)
        {
            return MessageBox.Show(owner, message, L.T("common.confirm"), MessageBoxButtons.YesNo,
                MessageBoxIcon.Question, MessageBoxDefaultButton.Button2, MessageOptions()) == DialogResult.Yes;
        }

        private bool Confirm(string message) => ConfirmStatic(this, message);

        private static MessageBoxOptions MessageOptions() =>
            L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* the panel is closing */ }
                return;
            }

            ApplyTexts();
            Localization.ApplyRtl(this);
            _ = ReloadAsync();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _languageSubscribed)
                Localization.LanguageChanged -= OnLanguageChanged;

            base.Dispose(disposing);
        }

        private static void ConfigureColumn(DataGridViewTextBoxColumn column, string property, int fillWeight)
        {
            column.DataPropertyName = property;
            column.Name = property;
            column.AutoSizeMode = DataGridViewAutoSizeColumnMode.Fill;
            column.FillWeight = fillWeight;
            column.SortMode = DataGridViewColumnSortMode.NotSortable;
            column.ReadOnly = true;
        }
    }
}
