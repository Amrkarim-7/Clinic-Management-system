using System;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Windows.Forms;
using ClinicManagement.Helpers;

namespace ClinicManagement.UI
{
    /// <summary>
    /// Theme picker of the Settings screen.
    ///
    /// One tile per theme with the six palette shades of the theme as a small
    /// colour preview, the localized theme name and a highlighted border on the
    /// selected tile. Selecting a tile raises <see cref="ThemeSelected"/>; the
    /// Settings screen persists the key for the logged-in user and applies it
    /// immediately through <see cref="UiStyle.SetTheme"/>.
    ///
    /// The tiles are rebuilt from <see cref="UiStyle.Themes"/>, so a new theme
    /// only has to be added to <see cref="ThemePresets"/>.
    /// </summary>
    public sealed class ThemePickerControl : UserControl
    {
        private sealed class ThemeTile
        {
            public Theme Theme = ThemePresets.Default;
            public Panel Host = new Panel();
            public PictureBox Preview = new PictureBox();
            public Label Caption = new Label();
            public bool Selected;
        }

        /// <summary>Tile size in logical pixels (kept in sync with <see cref="BuildTiles"/>).</summary>
        private const int TileWidth = 150;
        private const int TileHeight = 96;
        private const int TileGap = 10;

        private readonly FlowLayoutPanel _flow;
        private readonly List<ThemeTile> _tiles = new List<ThemeTile>();

        private string _selectedKey = UiStyle.CurrentThemeKey;
        private bool _raiseSelectionEvents = true;
        private bool _adjustingHeight;

        public ThemePickerControl()
        {
            AutoSize = false;
            BackColor = Color.Transparent;
            Margin = new Padding(0);
            MinimumSize = new Size(TileWidth + TileGap, TileHeight + TileGap);

            _flow = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = true,
                BackColor = Color.Transparent,
                Margin = new Padding(0),
                Padding = new Padding(0)
            };

            Controls.Add(_flow);

            BuildTiles();
            ApplyLanguage();
            AdjustHeightToTiles();
        }

        /// <summary>
        /// Height needed for the tiles at the given width, so the flow panel wraps
        /// into as many rows as the current card allows (no clipped tiles).
        /// </summary>
        public override Size GetPreferredSize(Size proposedSize)
        {
            int width = proposedSize.Width;
            if (width <= 0 || width >= 100000)
                width = Width;

            return new Size(Math.Max(width, MinimumSize.Width), TilesHeight(width));
        }

        private int TilesHeight(int width)
        {
            if (_tiles.Count == 0) return TileHeight + TileGap;

            int columns = Math.Max(1, Math.Max(width, MinimumSize.Width) / (TileWidth + TileGap));
            int rows = (_tiles.Count + columns - 1) / columns;
            return rows * (TileHeight + TileGap);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            AdjustHeightToTiles();
        }

        protected override void OnLayout(LayoutEventArgs levent)
        {
            base.OnLayout(levent);
            AdjustHeightToTiles();
        }

        /// <summary>Grows / shrinks the control so every wrapped tile row is visible.</summary>
        private void AdjustHeightToTiles()
        {
            if (_adjustingHeight || _tiles.Count == 0 || Width <= 0) return;

            int wanted = TilesHeight(Width);
            if (Math.Abs(Height - wanted) <= 1) return;

            _adjustingHeight = true;
            try
            {
                Height = wanted;
            }
            finally
            {
                _adjustingHeight = false;
            }
        }

        /// <summary>Raised when the user picks another theme (not on programmatic changes).</summary>
        public event EventHandler? ThemeSelected;

        /// <summary>Key of the selected theme.</summary>
        public string SelectedKey => _selectedKey;

        /// <summary>
        /// Selects a theme without raising <see cref="ThemeSelected"/>
        /// (used when the screen loads the saved value).
        /// </summary>
        public void SetSelectedKey(string? key)
        {
            _selectedKey = ThemePresets.NormalizeKey(key);

            _raiseSelectionEvents = false;
            try
            {
                UpdateSelectionVisuals();
            }
            finally
            {
                _raiseSelectionEvents = true;
            }
        }

        /// <summary>Re-labels every tile after a language switch.</summary>
        public void ApplyLanguage()
        {
            foreach (ThemeTile tile in _tiles)
            {
                tile.Caption.Text = L.T(tile.Theme.DisplayKey);
                tile.Caption.TextAlign = L.IsRtl
                    ? ContentAlignment.MiddleCenter
                    : ContentAlignment.MiddleCenter;
            }

            UpdateSelectionVisuals();
        }

        /// <summary>Re-applies the theme colours (after a global theme change).</summary>
        public void ApplyTheme()
        {
            SuspendLayout();
            try
            {
                foreach (ThemeTile tile in _tiles)
                {
                    tile.Host.BackColor = UiStyle.CurrentTheme.Surface;
                    tile.Preview.Image?.Dispose();
                    tile.Preview.Image = UiStyle.CreateThemePreview(
                        tile.Theme,
                        new Size(tile.Host.Width - 16, 22));
                    tile.Preview.BackColor = tile.Theme.Surface;
                    tile.Host.Invalidate();
                }
            }
            finally
            {
                ResumeLayout(true);
            }

            UpdateSelectionVisuals();
        }

        // ------------------------------------------------------------------
        //  Build
        // ------------------------------------------------------------------
        private void BuildTiles()
        {
            _flow.SuspendLayout();
            try
            {
                foreach (Theme theme in UiStyle.Themes)
                {
                    var tile = new ThemeTile { Theme = theme };

                    var host = new Panel
                    {
                        Size = new Size(150, 96),
                        Margin = new Padding(0, 0, 10, 10),
                        Cursor = Cursors.Hand,
                        BackColor = UiStyle.CurrentTheme.Surface,
                        Padding = new Padding(8)
                    };

                    var preview = new PictureBox
                    {
                        Dock = DockStyle.Top,
                        Height = 26,
                        SizeMode = PictureBoxSizeMode.StretchImage,
                        Image = UiStyle.CreateThemePreview(theme, new Size(134, 26)),
                        Cursor = Cursors.Hand,
                        BackColor = theme.Surface
                    };

                    var caption = new Label
                    {
                        Dock = DockStyle.Fill,
                        Text = L.T(theme.DisplayKey),
                        Font = UiStyle.DefaultFont,
                        ForeColor = UiStyle.TextPrimary,
                        TextAlign = ContentAlignment.MiddleCenter,
                        AutoSize = false,
                        Cursor = Cursors.Hand,
                        BackColor = Color.Transparent
                    };

                    host.Paint += OnTilePaint;
                    host.Click += OnTileClick;
                    preview.Click += OnTileClick;
                    caption.Click += OnTileClick;

                    host.Controls.Add(caption);
                    host.Controls.Add(preview);

                    tile.Host = host;
                    tile.Preview = preview;
                    tile.Caption = caption;
                    host.Tag = tile;

                    _tiles.Add(tile);
                    _flow.Controls.Add(host);
                }
            }
            finally
            {
                _flow.ResumeLayout(true);
            }
        }

        private void OnTileClick(object? sender, EventArgs e)
        {
            ThemeTile? tile = (sender as Control)?.Tag as ThemeTile ?? sender as ThemeTile;
            tile ??= (sender as Control)?.Parent?.Tag as ThemeTile;

            if (tile == null) return;
            if (string.Equals(_selectedKey, tile.Theme.Key, StringComparison.OrdinalIgnoreCase))
                return;

            _selectedKey = tile.Theme.Key;
            UpdateSelectionVisuals();

            if (_raiseSelectionEvents)
                ThemeSelected?.Invoke(this, EventArgs.Empty);
        }

        private void OnTilePaint(object? sender, PaintEventArgs e)
        {
            if (sender is not Panel host || host.Tag is not ThemeTile tile) return;

            e.Graphics.SmoothingMode = SmoothingMode.AntiAlias;

            Rectangle bounds = new Rectangle(0, 0, host.Width - 1, host.Height - 1);
            int radius = host.LogicalToDeviceUnits(10);

            using GraphicsPath path = UiStyle.CreateRoundedPath(bounds, radius);
            using var pen = new Pen(tile.Selected ? UiStyle.Maroon : UiStyle.Border,
                                    tile.Selected ? 2f : 1f);
            e.Graphics.DrawPath(pen, path);
        }

        private void UpdateSelectionVisuals()
        {
            foreach (ThemeTile tile in _tiles)
            {
                tile.Selected = string.Equals(_selectedKey, tile.Theme.Key, StringComparison.OrdinalIgnoreCase);
                tile.Caption.Font = tile.Selected ? UiStyle.BoldFont : UiStyle.DefaultFont;
                tile.Caption.ForeColor = tile.Selected ? UiStyle.Maroon : UiStyle.TextPrimary;
                tile.Host.Invalidate();
            }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                foreach (ThemeTile tile in _tiles)
                {
                    tile.Preview.Image?.Dispose();
                    tile.Preview.Image = null;
                }
            }

            base.Dispose(disposing);
        }
    }
}
