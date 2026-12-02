using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows.Forms;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Image viewer of the patient files module (JPG / PNG).
    ///
    /// The bytes come from the database (PatientFiles.FileData), they are copied
    /// into a Bitmap so the stream can be released immediately, and the user can
    /// fit the image, zoom, open it in the default Windows viewer or save a copy.
    /// </summary>
    public sealed class FileViewerForm : Form
    {
        private readonly PatientFile _file;
        private readonly Bitmap? _image;
        private readonly bool _languageSubscribed;

        private readonly Label _lblTitle;
        private readonly Label _lblInfo;
        private readonly Panel _viewport;
        private readonly PictureBox _picture;

        private readonly Button _btnZoomIn;
        private readonly Button _btnZoomOut;
        private readonly Button _btnFit;
        private readonly Button _btnActual;
        private readonly Button _btnOpenExternally;
        private readonly Button _btnSaveAs;
        private readonly Button _btnClose;

        private double _zoom = 1d;
        private bool _fit = true;

        public FileViewerForm(PatientFile file)
        {
            _file = file ?? throw new ArgumentNullException(nameof(file));
            _image = TryCreateImage(file.FileData);

            Text = L.T("files.previewTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.Background;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.Sizable;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(900, 680);
            MinimumSize = new Size(560, 420);

            // ---------------- Header ----------------
            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 56,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = Text + " - " + _file.FileName,
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            // ---------------- Info ----------------
            _lblInfo = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 30,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft,
                AutoEllipsis = true,
                Padding = new Padding(4, 0, 4, 0)
            };

            // ---------------- Image ----------------
            _viewport = new Panel
            {
                Dock = DockStyle.Fill,
                AutoScroll = true,
                BackColor = Color.FromArgb(245, 245, 245),
                BorderStyle = BorderStyle.FixedSingle
            };

            _picture = new PictureBox
            {
                Location = new Point(0, 0),
                SizeMode = PictureBoxSizeMode.Zoom,
                BackColor = Color.White,
                Image = _image
            };
            _viewport.Controls.Add(_picture);
            _viewport.Resize += (_, _) =>
            {
                if (_fit) ApplyFit();
            };

            // ---------------- Buttons ----------------
            _btnZoomIn = new RoundedButton { Text = "+", Width = 50 };
            UiStyle.StyleSecondaryButton(_btnZoomIn);
            _btnZoomIn.Click += (_, _) => ChangeZoom(1.25d);

            _btnZoomOut = new RoundedButton { Text = "-", Width = 50 };
            UiStyle.StyleSecondaryButton(_btnZoomOut);
            _btnZoomOut.Click += (_, _) => ChangeZoom(0.8d);

            _btnFit = new RoundedButton { Text = L.T("files.fitToWindow"), Width = 140 };
            UiStyle.StyleSecondaryButton(_btnFit);
            _btnFit.Click += (_, _) =>
            {
                _fit = true;
                ApplyFit();
            };

            _btnActual = new RoundedButton { Text = L.T("files.actualSize"), Width = 140 };
            UiStyle.StyleSecondaryButton(_btnActual);
            _btnActual.Click += (_, _) =>
            {
                _fit = false;
                _zoom = 1d;
                ApplyZoom();
            };

            _btnOpenExternally = new RoundedButton { Text = L.T("files.openExternally"), Width = 170 };
            UiStyle.StyleSecondaryButton(_btnOpenExternally);
            _btnOpenExternally.Click += OnOpenExternallyClick;

            _btnSaveAs = new RoundedButton { Text = L.T("files.saveAs"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnSaveAs);
            _btnSaveAs.Click += OnSaveAsClick;

            _btnClose = new RoundedButton { Text = L.T("common.close"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnClose);
            _btnClose.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(
                _btnZoomIn, _btnZoomOut, _btnFit, _btnActual, _btnOpenExternally, _btnSaveAs, _btnClose);

            Controls.Add(_viewport);
            Controls.Add(_lblInfo);
            Controls.Add(buttons);
            Controls.Add(header);

            CancelButton = _btnClose;

            ApplyLanguage();

            if (_image == null)
            {
                ShowUnavailable();
            }

            Localization.LanguageChanged += OnLanguageChanged;
            _languageSubscribed = true;
        }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);
            Localization.ApplyRtl(this);
            ApplyFit();
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_languageSubscribed)
                    Localization.LanguageChanged -= OnLanguageChanged;

                _picture.Image = null;
                _image?.Dispose();
            }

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
        //  Zoom
        // ------------------------------------------------------------------
        private void ChangeZoom(double factor)
        {
            if (_image == null) return;

            _fit = false;
            _zoom = Math.Max(0.1d, Math.Min(4d, _zoom * factor));
            ApplyZoom();
        }

        private void ApplyFit()
        {
            if (_image == null || _viewport.ClientSize.Width <= 0 || _viewport.ClientSize.Height <= 0)
                return;

            double scale = Math.Min(
                _viewport.ClientSize.Width / (double)_image.Width,
                _viewport.ClientSize.Height / (double)_image.Height);

            _zoom = Math.Max(0.05d, Math.Min(1d, scale));
            ApplyZoom();
        }

        private void ApplyZoom()
        {
            if (_image == null) return;

            _picture.SizeMode = PictureBoxSizeMode.Zoom;
            _picture.Size = new Size(
                Math.Max(16, (int)Math.Round(_image.Width * _zoom)),
                Math.Max(16, (int)Math.Round(_image.Height * _zoom)));

            _lblInfo.Text = BuildInfoText();
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private void OnOpenExternallyClick(object? sender, EventArgs e)
        {
            try
            {
                string folder = Path.Combine(Path.GetTempPath(), "ClinicMS", "PatientFiles");

                if (!Directory.Exists(folder))
                    Directory.CreateDirectory(folder);

                string path = Path.Combine(folder, _file.FileID + "_" + Path.GetFileName(_file.FileName));

                File.WriteAllBytes(path, _file.FileData ?? Array.Empty<byte>());

                Process.Start(new ProcessStartInfo(path) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Logger.Error("Could not open patient file " + _file.FileID + " externally.", ex);

                MessageBox.Show(this, L.T("files.openFailed"), L.T("common.warning"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        private void OnSaveAsClick(object? sender, EventArgs e)
        {
            using var dialog = new SaveFileDialog
            {
                Title = L.T("files.saveAs"),
                FileName = _file.FileName,
                Filter = L.T("files.saveFilter"),
                OverwritePrompt = true,
                AddExtension = true
            };

            if (dialog.ShowDialog(this) != DialogResult.OK) return;

            try
            {
                File.WriteAllBytes(dialog.FileName, _file.FileData ?? Array.Empty<byte>());

                MessageBox.Show(this, L.T("files.exported"), L.T("common.info"),
                    MessageBoxButtons.OK, MessageBoxIcon.Information);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save a copy of patient file " + _file.FileID + ".", ex);

                MessageBox.Show(this, L.T("files.exportFailed"), L.T("common.warning"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning);
            }
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        private void ShowUnavailable()
        {
            _viewport.Visible = false;
            _lblInfo.Text = L.T("files.cannotPreview");

            _btnZoomIn.Enabled = false;
            _btnZoomOut.Enabled = false;
            _btnFit.Enabled = false;
            _btnActual.Enabled = false;
        }

        private string BuildInfoText()
        {
            string size = PatientFilesPanel.FormatSize(_file.FileSizeBytes);
            string zoom = (_zoom * 100d).ToString("0", Localization.FormatCulture) + "%";

            return _file.FileName + "  |  " + (_file.FileType ?? "-") + "  |  " + size +
                   "  |  " + Localization.FormatDateTime(_file.UploadDate) + "  |  " + zoom;
        }

        private static Bitmap? TryCreateImage(byte[]? data)
        {
            if (data == null || data.Length == 0) return null;

            try
            {
                // Copy the pixels so the stream is released at once.
                using var stream = new MemoryStream(data);
                using Image loaded = Image.FromStream(stream, useEmbeddedColorManagement: false,
                    validateImageData: true);

                return new Bitmap(loaded);
            }
            catch (Exception ex)
            {
                Logger.Warn("The image of the patient file could not be decoded: " + ex.Message);
                return null;
            }
        }

        private void ApplyLanguage()
        {
            _lblTitle.Text = L.T("files.previewTitle") + " - " + _file.FileName;
            _lblInfo.Text = _image == null ? L.T("files.cannotPreview") : BuildInfoText();

            _btnFit.Text = L.T("files.fitToWindow");
            _btnActual.Text = L.T("files.actualSize");
            _btnOpenExternally.Text = L.T("files.openExternally");
            _btnSaveAs.Text = L.T("files.saveAs");
            _btnClose.Text = L.T("common.close");

            ContentAlignment alignment = L.IsRtl
                ? ContentAlignment.MiddleRight
                : ContentAlignment.MiddleLeft;

            _lblInfo.TextAlign = alignment;
        }
    }
}
