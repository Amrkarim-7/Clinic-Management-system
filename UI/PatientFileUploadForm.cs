using System;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// "Upload file" dialog of the patient files module.
    ///
    /// The dialog only picks the file and the description; the upload itself
    /// (size / type / signature checks, database insert, audit) is performed by
    /// <see cref="PatientFileBLL.UploadAsync"/> so the caller can show the
    /// localized result.
    /// </summary>
    public sealed class PatientFileUploadForm : Form
    {
        private readonly Patient _patient;
        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblTarget;
        private readonly Label _lblPathCaption;
        private readonly Label _lblDescriptionCaption;
        private readonly Label _lblInfo;
        private readonly Label _lblError;

        private readonly TextBox _txtPath;
        private readonly TextBox _txtDescription;
        private readonly Button _btnBrowse;
        private readonly Button _btnUpload;
        private readonly Button _btnCancel;

        public PatientFileUploadForm(Patient patient)
        {
            _patient = patient ?? throw new ArgumentNullException(nameof(patient));

            Text = L.T("files.uploadTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(680, 340);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = Text,
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblTarget = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Maroon,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 0, 6)
            };

            _lblPathCaption = CreateCaption();
            _lblDescriptionCaption = CreateCaption();

            _txtPath = new TextBox { Dock = DockStyle.Fill, ReadOnly = true, Margin = new Padding(0, 8, 8, 8) };
            UiStyle.StyleTextBox(_txtPath);

            _txtDescription = new TextBox { Dock = DockStyle.Fill, Margin = new Padding(0, 8, 0, 8) };
            UiStyle.StyleTextBox(_txtDescription);

            _btnBrowse = new RoundedButton { Text = L.T("files.browse"), Width = 110, Margin = new Padding(0) };
            UiStyle.StyleSecondaryButton(_btnBrowse);
            _btnBrowse.Click += OnBrowseClick;

            _lblInfo = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            _lblError = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0)
            };

            _btnUpload = new RoundedButton { Text = L.T("files.upload"), Width = 140 };
            UiStyle.StylePrimaryButton(_btnUpload);
            _btnUpload.Click += OnUploadClick;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnUpload, _btnCancel);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 3,
                RowCount = 7,
                Padding = new Padding(24, 14, 24, 10),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 150F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Absolute, 118F));

            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));   // target patient
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 36F));   // path caption? (uses column 0 caption)
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // path row
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 24F));   // description caption
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 44F));   // description row
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 34F));   // info
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // error

            body.Controls.Add(_lblTarget, 0, 0);
            body.SetColumnSpan(_lblTarget, 3);

            body.Controls.Add(_lblPathCaption, 0, 2);
            body.Controls.Add(_txtPath, 1, 2);
            body.Controls.Add(_btnBrowse, 2, 2);

            body.Controls.Add(_lblDescriptionCaption, 0, 4);
            body.Controls.Add(_txtDescription, 1, 4);
            body.SetColumnSpan(_txtDescription, 2);

            body.Controls.Add(_lblInfo, 0, 5);
            body.SetColumnSpan(_lblInfo, 3);

            body.Controls.Add(_lblError, 0, 6);
            body.SetColumnSpan(_lblError, 3);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnUpload;
            CancelButton = _btnCancel;

            ApplyLanguage();
            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        /// <summary>Full path of the file chosen by the user (null until chosen).</summary>
        public string? SelectedPath { get; private set; }

        /// <summary>Optional description typed by the user.</summary>
        public string? Description =>
            string.IsNullOrWhiteSpace(_txtDescription.Text) ? null : _txtDescription.Text.Trim();

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            Localization.ApplyRtl(this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing && _languageSubscribed)
                Localization.LanguageChanged -= OnLanguageChanged;

            base.Dispose(disposing);
        }

        private void OnLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => OnLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* the dialog is closing */ }
                return;
            }

            ApplyLanguage();
            Localization.ApplyRtl(this);
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private void OnBrowseClick(object? sender, EventArgs e)
        {
            using var dialog = new OpenFileDialog
            {
                Title = L.T("files.uploadTitle"),
                Filter = L.T("files.openFilter"),
                CheckFileExists = true,
                Multiselect = false
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            SelectedPath = dialog.FileName;
            _txtPath.Text = dialog.FileName;
            _lblError.Text = string.Empty;

            var info = new FileInfo(dialog.FileName);
            _lblInfo.Text = L.T("files.selectedInfo", info.Name, PatientFilesPanel.FormatSize(info.Length));
        }

        private void OnUploadClick(object? sender, EventArgs e)
        {
            _lblError.Text = string.Empty;

            if (string.IsNullOrWhiteSpace(SelectedPath) || !File.Exists(SelectedPath))
            {
                _lblError.Text = L.T("files.selectFile");
                return;
            }

            var info = new FileInfo(SelectedPath);

            ServiceResult validation = PatientFileBLL.ValidateSizeAndExtension(
                PatientFileBLL.NormalizeExtension(info.Name), info.Length);

            if (!validation.Success)
            {
                _lblError.Text = validation.Message;
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        // ------------------------------------------------------------------
        //  Localization / factories
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T("files.uploadTitle");
            _lblTitle.Text = Text;

            _lblTarget.Text = L.T("files.uploadTo", _patient.FullName);
            _lblPathCaption.Text = L.T("files.filePath");
            _lblDescriptionCaption.Text = L.T("files.description");

            _btnBrowse.Text = L.T("files.browse");
            _btnUpload.Text = L.T("files.upload");
            _btnCancel.Text = L.T("common.cancel");

            if (_lblInfo.Text.Length == 0)
                _lblInfo.Text = L.T("files.limits");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _lblTarget.TextAlign = alignment;
            _lblPathCaption.TextAlign = alignment;
            _lblDescriptionCaption.TextAlign = alignment;
            _lblInfo.TextAlign = alignment;
            _lblError.TextAlign = alignment;
        }

        private static Label CreateCaption()
        {
            return new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft,
                Margin = new Padding(0, 0, 8, 0)
            };
        }
    }
}
