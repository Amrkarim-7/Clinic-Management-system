using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Confirmation dialog of "Restore database".
    ///
    /// A restore replaces every table of the current database, so the dangerous
    /// action is only enabled after the operator explicitly ticks the confirmation
    /// check box. The dialog never touches the database: the caller runs
    /// <see cref="ClinicManagement.BLL.BackupBLL.RestoreAsync(string)"/> after
    /// <see cref="DialogResult.OK"/>.
    /// </summary>
    public sealed class RestoreDatabaseForm : Form
    {
        private readonly Label _lblTitle;
        private readonly Label _lblWarning;
        private readonly Label _lblFileCaption;
        private readonly Label _lblFile;
        private readonly Label _lblHint;
        private readonly CheckBox _chkConfirm;
        private readonly Button _btnRestore;
        private readonly Button _btnCancel;

        /// <summary>Creates the dialog for one backup file.</summary>
        public RestoreDatabaseForm(BackupFileInfo file)
        {
            if (file == null) throw new ArgumentNullException(nameof(file));

            Text = L.T("backup.restoreTitle");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(620, 400);

            var header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Text = L.T("backup.restoreTitle"),
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            header.Controls.Add(_lblTitle);

            _lblWarning = new Label
            {
                Text = L.T("backup.restoreWarning"),
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Danger,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 64,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblFileCaption = new Label
            {
                Text = L.T("backup.fileName"),
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 6, 0, 4)
            };
            UiStyle.StyleFieldLabel(_lblFileCaption);

            _lblFile = new Label
            {
                Text = file.FileName,
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 48,
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblHint = new Label
            {
                Text = L.T("backup.confirmAgain") + " " + L.T("backup.restartRequired"),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 52,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _chkConfirm = new CheckBox
            {
                Text = L.T("backup.iUnderstand"),
                AutoSize = false,
                Dock = DockStyle.Top,
                Height = 34,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Checked = false
            };

            _btnRestore = new RoundedButton
            {
                Text = L.T("backup.restoreNow"),
                Width = 160,
                Enabled = false
            };
            UiStyle.StyleDangerButton(_btnRestore);
            _btnRestore.Click += OnRestoreClick;

            // Enabled only after the user confirms the destructive operation.
            _chkConfirm.CheckedChanged += (_, _) => _btnRestore.Enabled = _chkConfirm.Checked;

            _btnCancel = new RoundedButton { Text = L.T("common.cancel"), Width = 120 };
            UiStyle.StyleSecondaryButton(_btnCancel);
            _btnCancel.DialogResult = DialogResult.Cancel;

            var buttons = UiStyle.CreateDialogButtonBar(_btnRestore, _btnCancel);

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 5,
                Padding = new Padding(24, 16, 24, 12),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 70F));   // warning
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // file caption
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));   // file name
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));   // hint
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // checkbox

            body.Controls.Add(_lblWarning, 0, 0);
            body.Controls.Add(_lblFileCaption, 0, 1);
            body.Controls.Add(_lblFile, 0, 2);
            body.Controls.Add(_lblHint, 0, 3);
            body.Controls.Add(_chkConfirm, 0, 4);

            Controls.Add(body);
            Controls.Add(buttons);
            Controls.Add(header);

            AcceptButton = _btnRestore;
            CancelButton = _btnCancel;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);
        }

        private void OnRestoreClick(object? sender, EventArgs e)
        {
            if (!_chkConfirm.Checked) return;

            DialogResult = DialogResult.OK;
            Close();
        }

        private void ApplyLanguage()
        {
            Text = L.T("backup.restoreTitle");
            _lblTitle.Text = Text;
            _lblWarning.Text = L.T("backup.restoreWarning");
            _lblFileCaption.Text = L.T("backup.fileName");
            _lblHint.Text = L.T("backup.confirmAgain") + " " + L.T("backup.restartRequired");
            _chkConfirm.Text = L.T("backup.iUnderstand");
            _btnRestore.Text = L.T("backup.restoreNow");
            _btnCancel.Text = L.T("common.cancel");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblWarning.TextAlign = alignment;
            _lblFile.TextAlign = alignment;
            _lblHint.TextAlign = alignment;
            _chkConfirm.TextAlign = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;

            _btnRestore.Enabled = _chkConfirm.Checked;
        }
    }
}
