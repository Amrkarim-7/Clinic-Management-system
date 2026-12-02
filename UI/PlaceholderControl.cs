using System;
using System.Drawing;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Friendly empty-state screen used for modules not implemented yet and
    /// whenever a list has no rows.
    ///
    /// Shows:
    ///  - a large Segoe MDL2 icon (inbox / placeholder glyph),
    ///  - a 19 pt title from the localization dictionary,
    ///  - an optional muted description line,
    ///  - an optional primary action button.
    ///
    /// All content is centered vertically and horizontally.
    /// RTL / LTR follows the current language.
    /// </summary>
    public sealed class PlaceholderControl : BaseUserControl
    {
        // ------------------------------------------------------------------
        //  State
        // ------------------------------------------------------------------
        private readonly string  _titleKey;
        private readonly string? _descriptionKey;

        private readonly Label  _lblIcon;
        private readonly Label  _lblTitle;
        private readonly Label  _lblDescription;
        private RoundedButton?  _btnAction;

        // The inner TableLayoutPanel that holds all content; exposed so callers
        // can inject an action button into it after construction.
        private readonly TableLayoutPanel _innerPanel;

        // ------------------------------------------------------------------
        //  Construction
        // ------------------------------------------------------------------
        public PlaceholderControl(string titleKey, string? descriptionKey = null)
        {
            _titleKey       = titleKey;
            _descriptionKey = descriptionKey;

            // ---- Glyph (Segoe MDL2 Assets, inbox icon) ----
            _lblIcon = new Label
            {
                Text     = "\uE8A0",   // Segoe MDL2 Assets: Inbox / empty-state glyph
                Font     = new Font("Segoe MDL2 Assets", 40F, FontStyle.Regular),
                ForeColor = UiStyle.TextMuted,
                AutoSize = true,
                Anchor   = AnchorStyles.None,
                BackColor = Color.Transparent,
                Margin   = new Padding(0, 0, 0, UiStyle.SpaceSM)
            };

            // ---- Title ----
            _lblTitle = new Label
            {
                AutoSize  = true,
                Font      = UiStyle.TitleFont,
                ForeColor = UiStyle.Maroon,
                TextAlign = ContentAlignment.MiddleCenter,
                Anchor    = AnchorStyles.None,
                Margin    = new Padding(0, 0, 0, UiStyle.SpaceXS),
                BackColor = Color.Transparent
            };

            // ---- Description ----
            _lblDescription = new Label
            {
                AutoSize    = true,
                Font        = UiStyle.DefaultFont,
                ForeColor   = UiStyle.TextMuted,
                TextAlign   = ContentAlignment.MiddleCenter,
                Anchor      = AnchorStyles.None,
                MaximumSize = new Size(680, 0),
                Margin      = new Padding(0),
                BackColor   = Color.Transparent
            };

            // ---- Inner content table (icon, title, description) ----
            _innerPanel = new TableLayoutPanel
            {
                AutoSize     = true,
                AutoSizeMode = AutoSizeMode.GrowAndShrink,
                ColumnCount  = 1,
                RowCount     = 3,
                Anchor       = AnchorStyles.None,
                BackColor    = Color.Transparent
            };
            _innerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _innerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _innerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _innerPanel.Controls.Add(_lblIcon,        0, 0);
            _innerPanel.Controls.Add(_lblTitle,       0, 1);
            _innerPanel.Controls.Add(_lblDescription, 0, 2);

            // ---- Outer centering wrapper ----
            var root = new TableLayoutPanel
            {
                Dock        = DockStyle.Fill,
                ColumnCount = 1,
                RowCount    = 3,
                BackColor   = Color.Transparent
            };
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            root.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 50F));
            root.Controls.Add(_innerPanel, 0, 1);

            Controls.Add(root);
        }

        // ------------------------------------------------------------------
        //  Optional primary action button
        // ------------------------------------------------------------------
        /// <summary>
        /// Adds a primary action button below the description.
        /// Call once after construction; subsequent calls are ignored.
        /// </summary>
        public void SetPrimaryAction(string labelKey, EventHandler onClick)
        {
            if (_btnAction != null) return;   // already set

            _btnAction = new RoundedButton
            {
                Text        = L.T(labelKey),
                Anchor      = AnchorStyles.None,
                Margin      = new Padding(0, UiStyle.SpaceMD, 0, 0),
                CornerRadius = 10
            };
            UiStyle.StylePrimaryButton(_btnAction);
            _btnAction.Click += onClick;

            // Add a 4th row for the button
            _innerPanel.RowCount = 4;
            _innerPanel.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            _innerPanel.Controls.Add(_btnAction, 0, 3);
        }

        // ------------------------------------------------------------------
        //  BaseUserControl overrides
        // ------------------------------------------------------------------
        public override string TitleKey => _titleKey;

        protected override void ApplyLanguage()
        {
            _lblTitle.Text = L.T(_titleKey);
            _lblDescription.Text = string.IsNullOrEmpty(_descriptionKey)
                ? string.Empty
                : L.T(_descriptionKey);

            if (_btnAction != null)
                _btnAction.Text = string.Empty;   // refreshed externally if needed
        }
    }
}
