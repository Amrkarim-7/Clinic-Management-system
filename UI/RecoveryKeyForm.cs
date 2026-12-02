using System;
using System.Drawing;
using System.Drawing.Printing;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Shows a newly generated recovery key exactly once.
    ///
    /// The plaintext key is passed in memory only (it is never read back from the
    /// database, which stores a PBKDF2 hash). The window offers a Copy button, a
    /// printable key slip and a warning; it cannot be closed before the
    /// "I saved it" check box is ticked.
    /// </summary>
    public sealed class RecoveryKeyForm : Form
    {
        private readonly string _username;
        private readonly string _key;          // canonical (24 characters, no dashes)
        private readonly string _displayKey;    // XXXX-XXXX-XXXX-XXXX-XXXX-XXXX

        private readonly Panel _header;
        private readonly Label _lblTitle;
        private readonly Label _lblWarning;
        private readonly Label _lblAccount;
        private readonly Label _lblKeyCaption;
        private readonly TextBox _txtKey;
        private readonly Label _lblHint;
        private readonly Button _btnCopy;
        private readonly Button _btnPrint;
        private readonly Label _lblStatus;
        private readonly CheckBox _chkSaved;
        private readonly Button _btnClose;

        private bool _languageSubscribed;

        /// <summary>
        /// Creates the dialog for a freshly generated key.
        /// </summary>
        /// <param name="username">Account that owns the key.</param>
        /// <param name="recoveryKey">Canonical or formatted key (24 usable characters).</param>
        public RecoveryKeyForm(string? username, string? recoveryKey)
        {
            _username = string.IsNullOrWhiteSpace(username) ? L.T("common.none") : username!.Trim();
            _key = RecoveryKeyBLL.NormalizeKey(recoveryKey);
            _displayKey = RecoveryKeyBLL.FormatKey(_key);

            Text = L.T("recovery.title");
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.White;
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(620, 500);

            // ---------------- Header ----------------
            _header = new Panel
            {
                Dock = DockStyle.Top,
                Height = 60,
                BackColor = UiStyle.Maroon,
                Padding = new Padding(18, 0, 18, 0)
            };

            _lblTitle = new Label
            {
                Font = UiStyle.HeaderFont,
                ForeColor = UiStyle.White,
                AutoSize = false,
                Dock = DockStyle.Fill,
                TextAlign = ContentAlignment.MiddleLeft,
                BackColor = Color.Transparent
            };
            _header.Controls.Add(_lblTitle);

            // ---------------- Body ----------------
            _lblWarning = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.Danger,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblAccount = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.DefaultFont,
                ForeColor = UiStyle.TextPrimary,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _lblKeyCaption = new Label
            {
                AutoSize = true,
                Font = UiStyle.BoldFont,
                ForeColor = UiStyle.TextPrimary,
                Margin = new Padding(0, 4, 0, 4)
            };
            UiStyle.StyleFieldLabel(_lblKeyCaption);
            _lblKeyCaption.Font = UiStyle.BoldFont;

            _txtKey = new TextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                BackColor = Color.White,
                ForeColor = UiStyle.TextPrimary,
                Font = new Font(UiStyle.MonoFont.FontFamily, 16F, FontStyle.Bold),
                TextAlign = HorizontalAlignment.Center,
                Text = _displayKey
            };

            _lblHint = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.TextMuted,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _btnCopy = new RoundedButton { Width = 120, Height = 34 };
            UiStyle.StyleSecondaryButton(_btnCopy);
            _btnCopy.Click += OnCopyClick;

            _btnPrint = new RoundedButton { Width = 120, Height = 34 };
            UiStyle.StyleSecondaryButton(_btnPrint);
            _btnPrint.Click += OnPrintClick;

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0, 6, 0, 0)
            };
            buttons.Controls.Add(_btnCopy);
            buttons.Controls.Add(_btnPrint);

            _lblStatus = new Label
            {
                AutoSize = false,
                Dock = DockStyle.Fill,
                Font = UiStyle.SmallFont,
                ForeColor = UiStyle.Success,
                TextAlign = ContentAlignment.MiddleLeft
            };

            _chkSaved = new CheckBox
            {
                AutoSize = true,
                Margin = new Padding(0, 10, 0, 0)
            };
            UiStyle.StyleTextBox(_chkSaved);
            _chkSaved.CheckedChanged += OnSavedChanged;

            var body = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 9,
                Padding = new Padding(24, 16, 24, 12),
                BackColor = UiStyle.White
            };
            body.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100F));
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 62F));   // warning
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 32F));   // account
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // key caption
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));   // key box
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 40F));   // hint
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // copy / print
            body.RowStyles.Add(new RowStyle(SizeType.Absolute, 30F));   // status
            body.RowStyles.Add(new RowStyle(SizeType.AutoSize));        // check box
            body.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));   // spacer

            body.Controls.Add(_lblWarning, 0, 0);
            body.Controls.Add(_lblAccount, 0, 1);
            body.Controls.Add(_lblKeyCaption, 0, 2);
            body.Controls.Add(_txtKey, 0, 3);
            body.Controls.Add(_lblHint, 0, 4);
            body.Controls.Add(buttons, 0, 5);
            body.Controls.Add(_lblStatus, 0, 6);
            body.Controls.Add(_chkSaved, 0, 7);

            // ---------------- Footer ----------------
            _btnClose = new RoundedButton { Width = 140 };
            UiStyle.StylePrimaryButton(_btnClose);
            _btnClose.Enabled = false;
            _btnClose.Click += OnCloseClick;

            var footer = UiStyle.CreateDialogButtonBar(_btnClose);

            Controls.Add(body);
            Controls.Add(footer);
            Controls.Add(_header);

            AcceptButton = null;
        }

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            ApplyLanguage();
            Localization.ApplyRtl(this);

            if (!_languageSubscribed)
            {
                Localization.LanguageChanged += HandleLanguageChanged;
                _languageSubscribed = true;
            }

            _chkSaved.Focus();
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

        /// <summary>
        /// The window cannot be closed (Close button or X) before the user confirms
        /// that the key was saved. Application shutdown is not blocked.
        /// </summary>
        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            if (!_chkSaved.Checked &&
                (e.CloseReason == CloseReason.UserClosing || e.CloseReason == CloseReason.None))
            {
                e.Cancel = true;

                MessageBox.Show(this, L.T("recovery.savedRequired"), L.T("common.warning"),
                    MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1,
                    L.IsRtl ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign : 0);

                _chkSaved.Focus();
                return;
            }

            base.OnFormClosing(e);
        }

        private void HandleLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => HandleLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* closing */ }
                return;
            }

            ApplyLanguage();
            Invalidate(true);
        }

        // ------------------------------------------------------------------
        //  Actions
        // ------------------------------------------------------------------
        private void OnCopyClick(object? sender, EventArgs e)
        {
            try
            {
                if (!string.IsNullOrEmpty(_displayKey))
                {
                    Clipboard.SetText(_displayKey);
                    _lblStatus.ForeColor = UiStyle.Success;
                    _lblStatus.Text = L.T("recovery.copied");
                }
            }
            catch (Exception ex)
            {
                Logger.Error("Could not copy the recovery key to the clipboard.", ex);
                _lblStatus.ForeColor = UiStyle.Danger;
                _lblStatus.Text = L.T("msg.error");
            }
        }

        private void OnPrintClick(object? sender, EventArgs e)
        {
            try
            {
                using PrintDocument document = BuildDocument();

                using var preview = new PrintPreviewDialog
                {
                    Document = document,
                    Text = L.T("recovery.print"),
                    Width = 900,
                    Height = 640,
                    UseAntiAlias = true
                };

                preview.ShowDialog(this);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not print the recovery key.", ex);
                _lblStatus.ForeColor = UiStyle.Danger;
                _lblStatus.Text = L.T("recovery.print") + ": " + L.T("msg.error");
            }
        }

        private void OnSavedChanged(object? sender, EventArgs e)
        {
            _btnClose.Enabled = _chkSaved.Checked;
        }

        private void OnCloseClick(object? sender, EventArgs e)
        {
            if (!_chkSaved.Checked)
            {
                _lblStatus.ForeColor = UiStyle.Danger;
                _lblStatus.Text = L.T("recovery.savedRequired");
                _chkSaved.Focus();
                return;
            }

            DialogResult = DialogResult.OK;
            Close();
        }

        // ------------------------------------------------------------------
        //  Printing (one small key slip)
        // ------------------------------------------------------------------
        private PrintDocument BuildDocument()
        {
            var document = new PrintDocument { DocumentName = L.T("recovery.printTitle") };
            document.PrintPage += OnPrintPage;
            return document;
        }

        private void OnPrintPage(object? sender, PrintPageEventArgs e)
        {
            Graphics? g = e.Graphics;
            if (g == null) { e.HasMorePages = false; return; }

            Rectangle bounds = e.MarginBounds;
            bool rtl = L.IsRtl;

            var format = new StringFormat
            {
                Alignment = rtl ? StringAlignment.Far : StringAlignment.Near,
                FormatFlags = StringFormatFlags.LineLimit |
                              (rtl ? StringFormatFlags.DirectionRightToLeft : 0)
            };

            using var titleFont = new Font("Segoe UI", 18F, FontStyle.Bold);
            using var accountFont = new Font("Segoe UI", 12F, FontStyle.Regular);
            using var keyFont = new Font("Consolas", 22F, FontStyle.Bold);
            using var textFont = new Font("Segoe UI", 10F, FontStyle.Regular);
            using var smallFont = new Font("Segoe UI", 8.5F, FontStyle.Regular);
            using var textBrush = new SolidBrush(Color.Black);
            using var accentBrush = new SolidBrush(UiStyle.Maroon);
            using var rulePen = new Pen(UiStyle.Maroon, 2F);

            int y = bounds.Top;

            void DrawText(string text, Font font, Brush brush, int height)
            {
                var rectangle = new Rectangle(bounds.Left, y, bounds.Width, height);
                g.DrawString(text, font, brush, rectangle, format);
                y += height;
            }

            DrawText(L.T("app.title"), titleFont, accentBrush, 40);

            string clinic = Session.ClinicName;
            if (!string.IsNullOrWhiteSpace(clinic))
                DrawText(clinic, accountFont, textBrush, 26);

            y += 6;
            g.DrawLine(rulePen, bounds.Left, y, bounds.Right, y);
            y += 16;

            DrawText(L.T("recovery.printTitle"), accountFont, accentBrush, 28);
            DrawText(L.T("recovery.keyFor", _username), textFont, textBrush, 26);
            DrawText(NormalizeDigits(_displayKey), keyFont, textBrush, 46);
            DrawText(L.T("recovery.printHint"), textFont, textBrush, 56);

            y += 10;
            g.DrawLine(rulePen, bounds.Left, y, bounds.Right, y);
            y += 12;

            DrawText(L.T("recovery.printedOn", Localization.FormatDateTime(DateTime.Now)), smallFont, textBrush, 22);

            e.HasMorePages = false;
        }

        /// <summary>
        /// Keeps the Latin key readable on an Arabic page: the key itself is never
        /// mirrored, so it is drawn as a left-to-right neutral string.
        /// </summary>
        private static string NormalizeDigits(string key)
        {
            return string.IsNullOrEmpty(key) ? string.Empty : key.ToUpperInvariant();
        }

        // ------------------------------------------------------------------
        //  Localization
        // ------------------------------------------------------------------
        private void ApplyLanguage()
        {
            Text = L.T("recovery.title");
            _lblTitle.Text = L.T("recovery.title");
            _lblWarning.Text = L.T("recovery.onceWarning");
            _lblAccount.Text = L.T("recovery.keyFor", _username);
            _lblKeyCaption.Text = L.T("recovery.keyLabel");
            _lblHint.Text = L.T("recovery.keyHint");
            _btnCopy.Text = L.T("recovery.copy");
            _btnPrint.Text = L.T("recovery.print");
            _chkSaved.Text = L.T("recovery.iSaved");
            _btnClose.Text = L.T("common.close");

            ContentAlignment alignment = L.IsRtl ? ContentAlignment.MiddleRight : ContentAlignment.MiddleLeft;
            _lblWarning.TextAlign = alignment;
            _lblAccount.TextAlign = alignment;
            _lblHint.TextAlign = alignment;
            _lblStatus.TextAlign = alignment;

            _txtKey.Text = _displayKey;

            Localization.ApplyRtl(this);
        }
    }
}
