using System;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Base class for every screen (UserControl) loaded into MainForm.panelContainer.
    ///
    /// Responsibilities:
    ///  - subscribes to <see cref="Localization.LanguageChanged"/> and calls the
    ///    overridable <see cref="ApplyLanguage"/> method (runtime language switch),
    ///  - applies RTL / LTR recursively (ApplyDirection),
    ///  - provides permission checks and localized message helpers,
    ///  - provides RunSafeAsync so every DB call is awaited and every exception
    ///    is logged with a friendly message for the user.
    /// </summary>
    public class BaseUserControl : UserControl
    {
        private bool _languageSubscribed;
        private bool _timeFormatSubscribed;
        private bool _busy;

        public BaseUserControl()
        {
            DoubleBuffered = true;
            Font = UiStyle.DefaultFont;
            ForeColor = UiStyle.TextPrimary;
            BackColor = UiStyle.Background;
            Dock = DockStyle.Fill;
            AutoScaleMode = AutoScaleMode.Font;
        }

        /// <summary>Localization key of the screen title (used by the shell / navigation).</summary>
        public virtual string TitleKey => string.Empty;

        /// <summary>Localized screen title.</summary>
        public string Title => string.IsNullOrEmpty(TitleKey) ? string.Empty : L.T(TitleKey);

        /// <summary>True while a long-running operation is in progress.</summary>
        protected bool IsBusy => _busy;

        // ------------------------------------------------------------------
        //  Lifecycle
        // ------------------------------------------------------------------
        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);

            SubscribeLanguage();
            ApplyDirection();
            ApplyLanguage();
        }

        private void SubscribeLanguage()
        {
            if (!_languageSubscribed)
            {
                Localization.LanguageChanged += HandleLanguageChanged;
                _languageSubscribed = true;
            }

            if (!_timeFormatSubscribed)
            {
                Localization.TimeFormatChanged += HandleTimeFormatChanged;
                _timeFormatSubscribed = true;
            }
        }

        private void HandleTimeFormatChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => HandleTimeFormatChanged(sender, e))); }
                catch (InvalidOperationException) { /* control is being destroyed */ }
                return;
            }

            // Re-paint every text / grid cell so times follow the new format.
            ApplyLanguage();
            Invalidate(true);
        }

        private void HandleLanguageChanged(object? sender, EventArgs e)
        {
            if (IsDisposed || Disposing) return;

            if (InvokeRequired)
            {
                try { BeginInvoke(new Action(() => HandleLanguageChanged(sender, e))); }
                catch (InvalidOperationException) { /* control is being destroyed */ }
                return;
            }

            ApplyDirection();
            ApplyLanguage();
            Invalidate(true);
        }

        /// <summary>
        /// Override in every screen to refresh all texts after a language switch.
        /// </summary>
        protected virtual void ApplyLanguage()
        {
            // Base implementation does nothing.
        }

        /// <summary>Applies RightToLeft / RightToLeftLayout recursively.</summary>
        protected virtual void ApplyDirection()
        {
            Localization.ApplyRtl(this);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                if (_languageSubscribed)
                {
                    Localization.LanguageChanged -= HandleLanguageChanged;
                    _languageSubscribed = false;
                }

                if (_timeFormatSubscribed)
                {
                    Localization.TimeFormatChanged -= HandleTimeFormatChanged;
                    _timeFormatSubscribed = false;
                }
            }

            base.Dispose(disposing);
        }

        // ------------------------------------------------------------------
        //  Permissions
        // ------------------------------------------------------------------
        /// <summary>True when the logged-in user has the permission.</summary>
        protected bool Can(Permission permission) => PermissionService.CurrentUserCan(permission);

        /// <summary>Shows the localized "no permission" message.</summary>
        protected void DenyAccess()
        {
            ShowWarning(L.T("msg.noPermission"));
        }

        // ------------------------------------------------------------------
        //  Messages
        // ------------------------------------------------------------------
        protected void ShowInfo(string message)
        {
            MessageBox.Show(this, message, L.T("common.info"), MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        protected void ShowSuccess(string message)
        {
            MessageBox.Show(this, message, L.T("common.success"), MessageBoxButtons.OK, MessageBoxIcon.Information, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        protected void ShowWarning(string message)
        {
            MessageBox.Show(this, message, L.T("common.warning"), MessageBoxButtons.OK, MessageBoxIcon.Warning, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        /// <summary>Shows a friendly localized error; the technical details go to the log file.</summary>
        protected void ShowError(string message, Exception? exception = null)
        {
            if (exception != null)
                Logger.Error("UI error in " + GetType().Name + ": " + message, exception);

            // Never try to own a message box with a control that is already gone
            // (an async operation can complete after the screen was closed).
            if (IsDisposed || Disposing) return;

            MessageBox.Show(this, message, L.T("common.error"), MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1, MessageOptions());
        }

        /// <summary>Shows the generic localized error for an exception.</summary>
        protected void ShowUnexpectedError(Exception exception, string? context = null)
        {
            Logger.Error("Unexpected error in " + GetType().Name +
                         (string.IsNullOrEmpty(context) ? string.Empty : " (" + context + ")"), exception);
            ShowError(L.T("msg.error"));
        }

        protected bool Confirm(string message, string? title = null)
        {
            return MessageBox.Show(this, message, title ?? L.T("common.confirm"),
                MessageBoxButtons.YesNo, MessageBoxIcon.Question,
                MessageBoxDefaultButton.Button2, MessageOptions()) == DialogResult.Yes;
        }

        private static MessageBoxOptions MessageOptions()
        {
            return L.IsRtl
                ? MessageBoxOptions.RtlReading | MessageBoxOptions.RightAlign
                : 0;
        }

        // ------------------------------------------------------------------
        //  Async helper
        // ------------------------------------------------------------------
        /// <summary>
        /// Runs an async operation with a wait cursor, logs any exception and
        /// shows the generic localized error message.
        /// Returns true when the operation completed without an exception.
        /// </summary>
        protected async System.Threading.Tasks.Task<bool> RunSafeAsync(
            Func<System.Threading.Tasks.Task> operation,
            string? successMessage = null)
        {
            if (operation == null) return false;
            if (_busy) return false;

            SetBusy(true);
            try
            {
                await operation();

                if (!string.IsNullOrEmpty(successMessage))
                    ShowSuccess(successMessage);

                return true;
            }
            catch (Exception ex)
            {
                ShowUnexpectedError(ex);
                return false;
            }
            finally
            {
                SetBusy(false);
            }
        }

        /// <summary>Toggles the wait cursor while a long-running operation is in progress.</summary>
        protected void SetBusy(bool busy)
        {
            _busy = busy;

            try
            {
                UseWaitCursor = busy;
                Cursor = busy ? Cursors.WaitCursor : Cursors.Default;
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not change the busy state: " + ex.Message);
            }
        }
    }
}
