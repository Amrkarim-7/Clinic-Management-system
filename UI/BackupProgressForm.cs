using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Tiny modal splash shown while the automatic backup runs at application exit.
    ///
    /// The backup itself is executed by
    /// <see cref="BackupBLL.RunAutoBackupOnExitAsync"/> on a background thread, so
    /// the window stays responsive and the result can be logged / shown without
    /// blocking the shutdown for an unknown time.
    /// </summary>
    public sealed class BackupProgressForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblStatus;
        private readonly ProgressBar _progress;

        public BackupProgressForm()
        {
            Text = L.T("backup.title");
            Font = UiStyle.DefaultFont;
            BackColor = UiStyle.White;
            ForeColor = UiStyle.TextPrimary;
            StartPosition = FormStartPosition.CenterScreen;
            FormBorderStyle = FormBorderStyle.FixedToolWindow;
            ControlBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(460, 150);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 54,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(16, 0, 16, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T("backup.title"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblStatus = new Label
            {
                Text = L.T("backup.backingUp"),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 46,
                Padding = new Padding(16, 12, 16, 0),
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _progress = new ProgressBar
            {
                Dock = DockStyle.Bottom,
                Height = 18,
                Style = ProgressBarStyle.Marquee,
                MarqueeAnimationSpeed = 30,
                Margin = new Padding(16)
            };

            var body = new Panel
            {
                Dock = DockStyle.Fill,
                Padding = new Padding(16, 4, 16, 16),
                BackColor = UiStyle.White
            };
            body.Controls.Add(_lblStatus);
            body.Controls.Add(_progress);

            Controls.Add(body);
            Controls.Add(header);
        }

        /// <summary>Result of the automatic backup (null while it runs).</summary>
        public ServiceResult<string>? Result { get; private set; }

        /// <summary>
        /// Runs the automatic backup and closes the splash when it is finished.
        /// </summary>
        public static ServiceResult<string> Run(IWin32Window? owner)
        {
            using var form = new BackupProgressForm();
            form.ShowDialog(owner);

            return form.Result ?? ServiceResult<string>.FromData(string.Empty);
        }

        protected override void OnShown(EventArgs e)
        {
            base.OnShown(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            // OnShown cannot be async: the continuation returns to the message loop,
            // so the marquee keeps animating while the backup runs.
            RunBackupAsync();
        }

        private async void RunBackupAsync()
        {
            try
            {
                Result = await BackupBLL.RunAutoBackupOnExitAsync();
            }
            catch (Exception ex)
            {
                // RunAutoBackupOnExitAsync never throws; this is a last safety net.
                Logger.Error("The automatic backup window failed.", ex);
                Result = null;
            }
            finally
            {
                if (!IsDisposed && !Disposing)
                {
                    _progress.Style = ProgressBarStyle.Blocks;
                    Close();
                }
            }
        }

        private void ApplyLanguage()
        {
            Text = L.T("backup.title");
            _lblTitle.Text = L.T("backup.title");
            _lblStatus.Text = L.T("backup.backingUp");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblTitle.TextAlign = alignment;
            _lblStatus.TextAlign = alignment;
        }
    }
}
