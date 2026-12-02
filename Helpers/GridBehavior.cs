using System;
using System.Collections.Generic;
using System.ComponentModel;
using System.Drawing;
using System.Runtime.CompilerServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using ClinicManagement.BLL;
using ClinicManagement.Models;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// Shared row-hover behaviour of every DataGridView of the application.
    ///
    ///  - the row under the mouse gets a soft tint taken from the active theme
    ///    (<see cref="UiStyle.HoverRow"/>); the other rows keep their normal
    ///    background (white / alternating row colour),
    ///  - only the affected row is invalidated, so there is no full refresh and
    ///    no scroll jump,
    ///  - the tint never overrides a status colour: the screens set the status
    ///    colour in CellFormatting (e.g. <c>AppointmentVisuals</c>), which wins
    ///    over the row background,
    ///  - a theme switch re-applies the tint from the new theme.
    ///
    /// <see cref="UiStyle.StyleGrid"/> attaches this behaviour to every grid, so
    /// no screen can forget it.
    /// </summary>
    public sealed class GridHover
    {
        /// <summary>One instance per grid (weak keys: the grid owns the lifetime).</summary>
        private static readonly ConditionalWeakTable<DataGridView, GridHover> Registry =
            new ConditionalWeakTable<DataGridView, GridHover>();

        private static readonly object Sync = new object();

        private readonly DataGridView _grid;
        private int _hoverRowIndex = -1;
        private bool _themeSubscribed;

        private GridHover(DataGridView grid)
        {
            _grid = grid;

            _grid.CellMouseEnter += OnCellMouseEnter;
            _grid.CellMouseLeave += OnCellMouseLeave;
            _grid.MouseLeave += OnMouseLeave;
            _grid.MouseEnter += (_, _) => QueueHoverSync();
            _grid.Scroll += (_, _) => QueueHoverSync();
            _grid.Disposed += OnGridDisposed;

            // Repaint the open grids when the user switches theme (no restart).
            UiStyle.ThemeChanged += OnThemeChanged;
            _themeSubscribed = true;
        }

        /// <summary>Attaches the hover behaviour to a grid (idempotent).</summary>
        public static void Attach(DataGridView? grid)
        {
            if (grid == null) return;

            lock (Sync)
            {
                if (Registry.TryGetValue(grid, out _)) return;
                Registry.Add(grid, new GridHover(grid));
            }
        }

        /// <summary>True when the grid already has the hover behaviour.</summary>
        public static bool IsAttached(DataGridView grid)
        {
            return grid != null && Registry.TryGetValue(grid, out _);
        }

        /// <summary>
        /// Resets the hover state after the grid content was rebuilt (search,
        /// refresh): no stale row keeps a tint, and the row under the mouse is
        /// detected again on the next message loop turn.
        /// </summary>
        public static void ResetHover(DataGridView? grid)
        {
            if (grid == null) return;

            GridHover? hover;
            lock (Sync)
            {
                if (!Registry.TryGetValue(grid, out hover)) return;
            }

            // The rows were rebuilt from scratch: nothing to restore.
            hover._hoverRowIndex = -1;
            hover.QueueHoverSync();
        }

        // ------------------------------------------------------------------
        //  Hover paint
        // ------------------------------------------------------------------
        /// <summary>Base background of a row (white / alternating) before hover.</summary>
        private Color BaseRowBackColor(int rowIndex)
        {
            Color alternating = _grid.AlternatingRowsDefaultCellStyle.BackColor;
            if (rowIndex % 2 == 1 && !alternating.IsEmpty)
                return alternating;

            Color normal = _grid.DefaultCellStyle.BackColor;
            return normal.IsEmpty ? _grid.BackgroundColor : normal;
        }

        private void ApplyHover(int rowIndex, bool hovered)
        {
            if (_grid.IsDisposed || _grid.Disposing) return;
            if (rowIndex < 0 || rowIndex >= _grid.Rows.Count) return;

            DataGridViewRow row = _grid.Rows[rowIndex];
            row.DefaultCellStyle.BackColor = hovered ? UiStyle.HoverRow : BaseRowBackColor(rowIndex);

            // Only the affected row is repainted (no full grid refresh, no scroll jump).
            _grid.InvalidateRow(rowIndex);
        }

        private void OnCellMouseEnter(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex == _hoverRowIndex) return;

            int previous = _hoverRowIndex;
            _hoverRowIndex = e.RowIndex;

            ApplyHover(previous, false);
            ApplyHover(_hoverRowIndex, true);
        }

        private void OnCellMouseLeave(object? sender, DataGridViewCellEventArgs e)
        {
            if (e.RowIndex < 0 || e.RowIndex != _hoverRowIndex) return;

            // Moving between cells of the same row fires Leave + Enter: keep the tint.
            Point cursor = _grid.PointToClient(Cursor.Position);
            DataGridView.HitTestInfo hit = _grid.HitTest(cursor.X, cursor.Y);
            if (hit.RowIndex == e.RowIndex) return;

            int previous = _hoverRowIndex;
            _hoverRowIndex = -1;
            ApplyHover(previous, false);
        }

        private void OnMouseLeave(object? sender, EventArgs e)
        {
            if (_hoverRowIndex < 0) return;

            int previous = _hoverRowIndex;
            _hoverRowIndex = -1;
            ApplyHover(previous, false);
        }

        /// <summary>
        /// Re-detects the row under the mouse after a scroll / reload: the tint
        /// follows the row that is really under the cursor, and no stale row keeps
        /// a highlight when the list moves under a stationary mouse.
        /// </summary>
        private void QueueHoverSync()
        {
            if (_grid.IsDisposed || _grid.Disposing || !_grid.IsHandleCreated) return;

            try
            {
                // After the scroll / layout pass, so the hit test uses the new rows.
                _grid.BeginInvoke(new Action(SyncHoverToCursor));
            }
            catch (InvalidOperationException)
            {
                // The control is being destroyed.
            }
        }

        private void SyncHoverToCursor()
        {
            if (_grid.IsDisposed || _grid.Disposing) return;

            int rowIndex = -1;
            Point cursor = _grid.PointToClient(Cursor.Position);

            if (_grid.ClientRectangle.Contains(cursor))
            {
                DataGridView.HitTestInfo hit = _grid.HitTest(cursor.X, cursor.Y);
                if (hit.Type == DataGridViewHitTestType.Cell ||
                    hit.Type == DataGridViewHitTestType.RowHeader)
                {
                    rowIndex = hit.RowIndex;
                }
            }

            if (rowIndex == _hoverRowIndex) return;

            int previous = _hoverRowIndex;
            _hoverRowIndex = rowIndex;

            ApplyHover(previous, false);
            if (rowIndex >= 0) ApplyHover(rowIndex, true);
        }

        // ------------------------------------------------------------------
        //  Theme / lifetime
        // ------------------------------------------------------------------
        private void OnThemeChanged(object? sender, EventArgs e)
        {
            if (_grid.IsDisposed || _grid.Disposing)
            {
                Detach();
                return;
            }

            int previous = _hoverRowIndex;
            _hoverRowIndex = -1;
            if (previous >= 0) ApplyHover(previous, false);

            _grid.Invalidate();
        }

        private void OnGridDisposed(object? sender, EventArgs e)
        {
            Detach();
        }

        private void Detach()
        {
            if (_themeSubscribed)
            {
                UiStyle.ThemeChanged -= OnThemeChanged;
                _themeSubscribed = false;
            }

            lock (Sync)
            {
                if (Registry.TryGetValue(_grid, out _)) Registry.Remove(_grid);
            }
        }
    }

    /// <summary>
    /// Shared infinite-scroll behaviour of the paged grids.
    ///
    /// It replaces the old First / Previous / Next / Last pager:
    ///  - the first 50 rows (100 for the audit log, the BLL page size) are loaded
    ///    on open, on refresh and on every search / filter change,
    ///  - scrolling near the end of the loaded list appends the next chunk
    ///    without resetting the scroll position or the selection,
    ///  - a fixed total count (all pages, from SQL) is exposed through
    ///    <see cref="TotalCount"/>,
    ///  - a stale response is dropped through an internal load version, so a new
    ///    search can never be overwritten by an older chunk,
    ///  - two loads never run at the same time,
    ///  - a grid that has no SQL paging (users, clinics) is loaded once and then
    ///    chunked in memory, without changing the BLL,
    ///  - the rows are bound to a <see cref="BindingList{T}"/>: appending a chunk
    ///    keeps the scroll position, and no row is selected by default.
    /// </summary>
    /// <typeparam name="T">Row model of the grid.</typeparam>
    public sealed class GridBehavior<T> where T : class
    {
        /// <summary>Rows per chunk when the source has no server-side paging.</summary>
        public const int ClientChunkSize = 50;

        /// <summary>How many rows from the end of the loaded list trigger the next chunk.</summary>
        public const int LoadMoreThresholdRows = 5;

        private readonly DataGridView _grid;
        private readonly Func<int, Task<ServiceResult<PagedResult<T>>>>? _pageLoader;
        private readonly Func<Task<ServiceResult<List<T>>>>? _listLoader;
        private readonly Func<T, object> _keySelector;
        private readonly Action<string>? _onError;
        private readonly Action? _onChanged;
        private readonly Action<Exception, string>? _onException;

        /// <summary>All rows loaded so far (bound to the grid).</summary>
        private readonly BindingList<T> _rows = new BindingList<T> { AllowNew = false };

        /// <summary>Keys already in <see cref="_rows"/> — duplicate guard for appended chunks.</summary>
        private readonly HashSet<object> _loadedKeys = new HashSet<object>();

        /// <summary>Full result of a non-paged source (users, clinics), chunked in memory.</summary>
        private List<T> _clientItems = new List<T>();

        private int _pageNumber = 1;
        private int _totalCount;
        private bool _loading;
        private bool _loadingMore;
        private bool _pendingReload;
        private int _loadVersion;
        private bool _userSelectedRow;
        private bool _disposed;

        /// <summary>
        /// Creates the behaviour for a grid fed by a SQL paged BLL method.
        /// </summary>
        /// <param name="grid">Grid to bind and to extend on scroll.</param>
        /// <param name="pageLoader">Loads one page (1-based) through the BLL.</param>
        /// <param name="keySelector">Unique key of a row (duplicate guard).</param>
        /// <param name="onError">Shows a friendly message when the BLL returns a failure.</param>
        /// <param name="onChanged">Called when the rows / loading state change.</param>
        /// <param name="onException">Logs an unexpected exception of a scroll load.</param>
        public GridBehavior(
            DataGridView grid,
            Func<int, Task<ServiceResult<PagedResult<T>>>> pageLoader,
            Func<T, object> keySelector,
            Action<string>? onError = null,
            Action? onChanged = null,
            Action<Exception, string>? onException = null)
            : this(grid, keySelector, onError, onChanged, onException)
        {
            _pageLoader = pageLoader ?? throw new ArgumentNullException(nameof(pageLoader));
        }

        /// <summary>
        /// Creates the behaviour for a grid fed by a BLL method that returns the
        /// whole (small) list; the list is then chunked in memory, 50 rows at a time.
        /// </summary>
        public GridBehavior(
            DataGridView grid,
            Func<Task<ServiceResult<List<T>>>> listLoader,
            Func<T, object> keySelector,
            Action<string>? onError = null,
            Action? onChanged = null,
            Action<Exception, string>? onException = null)
            : this(grid, keySelector, onError, onChanged, onException)
        {
            _listLoader = listLoader ?? throw new ArgumentNullException(nameof(listLoader));
        }

        private GridBehavior(
            DataGridView grid,
            Func<T, object> keySelector,
            Action<string>? onError,
            Action? onChanged,
            Action<Exception, string>? onException)
        {
            _grid = grid ?? throw new ArgumentNullException(nameof(grid));
            _keySelector = keySelector ?? throw new ArgumentNullException(nameof(keySelector));
            _onError = onError;
            _onChanged = onChanged;
            _onException = onException;

            // Hover comes from the shared behaviour attached by UiStyle.StyleGrid.
            GridHover.Attach(_grid);

            // Infinite scroll: the grid is bound once to the observable list, then
            // chunks are appended to that list (no DataSource reset => no scroll jump).
            _grid.DataSource = _rows;

            _grid.CellMouseDown += (_, _) => _userSelectedRow = true;
            _grid.KeyDown += OnGridKeyDown;
            _grid.Scroll += OnGridScroll;
            _grid.MouseWheel += OnGridMouseWheel;
            _grid.Disposed += (_, _) => _disposed = true;
        }

        // ------------------------------------------------------------------
        //  Public state
        // ------------------------------------------------------------------
        /// <summary>Rows currently bound to the grid.</summary>
        public BindingList<T> Rows => _rows;

        /// <summary>Total number of rows matching the current search / filters (all chunks).</summary>
        public int TotalCount => _totalCount;

        /// <summary>Number of rows already loaded into the grid.</summary>
        public int LoadedCount => _rows.Count;

        /// <summary>True while a chunk is being loaded (first page or append).</summary>
        public bool IsLoading => _loading;

        /// <summary>True while an extra chunk is being appended.</summary>
        public bool IsLoadingMore => _loadingMore;

        /// <summary>True when more rows can still be appended.</summary>
        public bool HasMore => _rows.Count > 0 && _rows.Count < _totalCount;

        /// <summary>Row selected by the user (null when nothing is selected).</summary>
        public T? SelectedItem => _grid.CurrentRow?.DataBoundItem as T;

        /// <summary>The first page was (re)loaded (count label, totals bar, buttons).</summary>
        public event EventHandler? FirstPageLoaded;

        /// <summary>A chunk was appended to the list.</summary>
        public event EventHandler? RowsAppended;

        /// <summary>The loading state changed (subtle "loading more…" text).</summary>
        public event EventHandler? LoadingStateChanged;

        // ------------------------------------------------------------------
        //  Loads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads the FIRST chunk of the current search and replaces the list.
        /// A new search / filter change always goes through this method.
        /// </summary>
        public async Task ReloadAsync()
        {
            if (_disposed) return;

            // Invalidate any running query and start again from the first chunk.
            _loadVersion++;
            _pageNumber = 1;
            _pendingReload = false;

            await LoadFirstAsync();
        }

        private async Task LoadFirstAsync()
        {
            if (_disposed) return;

            // A query is already running: run once more when it finishes so the
            // newest search text is never lost.
            if (_loading)
            {
                _pendingReload = true;
                return;
            }

            int version = _loadVersion;
            _loading = true;
            SetLoadingMore(false);
            RaiseLoadingState();

            // Never "return" from inside the try block below: the pending-reload
            // handling at the end must always run, otherwise a search typed while
            // the previous page is still loading would be silently lost.
            bool superseded = false;
            bool applied = false;

            try
            {
                if (_pageLoader != null)
                {
                    ServiceResult<PagedResult<T>> result = await _pageLoader(1);

                    // A newer request superseded this one.
                    if (version != _loadVersion || _disposed)
                    {
                        superseded = true;
                    }
                    else if (!result.Success)
                    {
                        _onError?.Invoke(result.Message);
                    }
                    else
                    {
                        PagedResult<T> page = result.Data ?? new PagedResult<T>();
                        _totalCount = page.TotalCount;
                        _pageNumber = 2;
                        ReplaceRows(page.Items);
                        applied = true;
                    }
                }
                else if (_listLoader != null)
                {
                    ServiceResult<List<T>> result = await _listLoader();

                    if (version != _loadVersion || _disposed)
                    {
                        superseded = true;
                    }
                    else if (!result.Success)
                    {
                        _onError?.Invoke(result.Message);
                    }
                    else
                    {
                        _clientItems = result.Data ?? new List<T>();
                        _totalCount = _clientItems.Count;
                        _pageNumber = 2;

                        ReplaceRows(ClientChunk(1));
                        applied = true;
                    }
                }
            }
            finally
            {
                _loading = false;
            }

            if (_disposed) return;

            RaiseLoadingState();

            if (applied)
            {
                _onChanged?.Invoke();
                FirstPageLoaded?.Invoke(this, EventArgs.Empty);
            }

            // A newer search arrived during this load: run it now.
            if (_pendingReload || superseded)
            {
                _pendingReload = false;
                await LoadFirstAsync();
            }
        }

        /// <summary>
        /// Loads the next chunk and APPENDS it to the list. The scroll position and
        /// the user's selection are preserved; two loads never run at the same time.
        /// </summary>
        public async Task LoadMoreAsync()
        {
            if (_disposed) return;
            if (_loading) return;                                        // never run two loads at once
            if (_rows.Count == 0 || _rows.Count >= _totalCount) return;   // everything is loaded

            int version = _loadVersion;
            int pageToLoad = _pageNumber;

            _loading = true;
            SetLoadingMore(true);
            RaiseLoadingState();

            // Same rule as LoadFirstAsync: no early return inside the try block,
            // so a pending reload is never dropped.
            bool superseded = false;
            bool failed = false;
            bool changed = false;
            bool appended = false;

            try
            {
                List<T>? items = null;
                int total = 0;

                if (_pageLoader != null)
                {
                    ServiceResult<PagedResult<T>> result = await _pageLoader(pageToLoad);

                    // A new search superseded this chunk: drop it silently.
                    if (version != _loadVersion || _disposed)
                    {
                        superseded = true;
                    }
                    else if (!result.Success)
                    {
                        failed = true;
                        _onError?.Invoke(result.Message);
                    }
                    else
                    {
                        PagedResult<T> page = result.Data ?? new PagedResult<T>();
                        items = page.Items;
                        total = page.TotalCount;
                    }
                }
                else
                {
                    items = ClientChunk(pageToLoad);
                    total = _clientItems.Count;
                }

                if (!superseded && !failed && items != null)
                {
                    _totalCount = total;

                    int added = AppendRows(items);
                    if (added == 0)
                    {
                        // Nothing new (the data changed while scrolling): stop asking.
                        _totalCount = Math.Min(_totalCount, _rows.Count);
                    }
                    else
                    {
                        _pageNumber = pageToLoad + 1;
                        appended = true;
                    }

                    changed = true;
                }
            }
            finally
            {
                _loading = false;
                SetLoadingMore(false);
            }

            if (_disposed) return;

            RaiseLoadingState();

            if (changed)
            {
                _onChanged?.Invoke();
                if (appended) RowsAppended?.Invoke(this, EventArgs.Empty);
            }

            if (_pendingReload || superseded)
            {
                _pendingReload = false;
                await LoadFirstAsync();
            }
        }

        /// <summary>Loads the next chunk when the user is close to the end of the list.</summary>
        public async Task LoadMoreIfNearEndAsync()
        {
            try
            {
                if (_disposed || _grid.IsDisposed) return;
                if (_loading) return;
                if (_rows.Count == 0 || _rows.Count >= _totalCount) return;

                int first = _grid.FirstDisplayedScrollingRowIndex;
                if (first < 0) return;

                int lastVisible = first + Math.Max(1, _grid.DisplayedRowCount(true)) - 1;

                // The last ~5 rows are already visible: fetch the next chunk.
                if (lastVisible < _rows.Count - LoadMoreThresholdRows) return;

                await LoadMoreSafeAsync();
            }
            catch (Exception ex)
            {
                // A scroll event must never surface as an unhandled exception.
                _onException?.Invoke(ex, "LoadMoreIfNearEnd");
            }
        }

        private async Task LoadMoreSafeAsync()
        {
            try
            {
                await LoadMoreAsync();
            }
            catch (Exception ex)
            {
                _onException?.Invoke(ex, "LoadMore");
            }
        }

        // ------------------------------------------------------------------
        //  List helpers
        // ------------------------------------------------------------------
        /// <summary>Returns one in-memory chunk (1-based) of the non-paged source.</summary>
        private List<T> ClientChunk(int pageNumber)
        {
            int start = Math.Max(0, (pageNumber - 1) * ClientChunkSize);
            var chunk = new List<T>();

            for (int i = start; i < _clientItems.Count && chunk.Count < ClientChunkSize; i++)
                chunk.Add(_clientItems[i]);

            return chunk;
        }

        /// <summary>Replaces the whole list with the first chunk (search reset).</summary>
        private void ReplaceRows(IReadOnlyList<T> items)
        {
            _rows.RaiseListChangedEvents = false;
            _rows.Clear();
            _loadedKeys.Clear();

            foreach (T item in items)
            {
                if (item == null) continue;
                _rows.Add(item);
                _loadedKeys.Add(_keySelector(item));
            }

            _rows.RaiseListChangedEvents = true;
            _rows.ResetBindings();      // one full refresh; the grid goes back to the top

            _userSelectedRow = false;
            ClearGridSelection();
            ScrollGridToTop();

            // The rows are brand new: drop any hover index from the previous list.
            GridHover.ResetHover(_grid);
        }

        /// <summary>
        /// Appends a chunk to the bound list. Returns the number of rows added.
        /// No ResetBindings here: the DataGridView appends the new rows and keeps
        /// the current scroll position.
        /// </summary>
        private int AppendRows(IReadOnlyList<T> items)
        {
            int added = 0;

            foreach (T item in items)
            {
                if (item == null) continue;

                // Duplicate guard: the same row can never appear twice.
                if (!_loadedKeys.Add(_keySelector(item))) continue;

                _rows.Add(item);
                added++;
            }

            if (added == 0) return 0;

            // The grid must not end up with a row selected by default after a chunk
            // arrives. A selection made by the user is preserved.
            if (!_userSelectedRow)
            {
                ClearGridSelection();

                // WinForms can re-create the current cell during the layout pass that
                // follows the added rows, so clear it once more on the next turn.
                if (_grid.IsHandleCreated && !_grid.IsDisposed)
                {
                    try
                    {
                        _grid.BeginInvoke(new Action(() =>
                        {
                            if (!_userSelectedRow && !_disposed && !_grid.IsDisposed)
                                ClearGridSelection();
                        }));
                    }
                    catch (InvalidOperationException)
                    {
                        // The control is being destroyed.
                    }
                }
            }

            return added;
        }

        private void ClearGridSelection()
        {
            if (_grid.IsDisposed || _grid.Disposing) return;

            // ClearSelection removes the fill; clearing the current cell also
            // removes the focus rectangle of the first row.
            _grid.ClearSelection();
            if (_grid.CurrentCell != null) _grid.CurrentCell = null;
        }

        private void ScrollGridToTop()
        {
            if (_rows.Count == 0) return;

            try
            {
                _grid.FirstDisplayedScrollingRowIndex = 0;
            }
            catch (Exception ex) when (ex is InvalidOperationException || ex is ArgumentOutOfRangeException)
            {
                // The grid is not laid out yet — the reset already shows the first rows.
            }
        }

        private void SetLoadingMore(bool loading)
        {
            _loadingMore = loading;
        }

        private void RaiseLoadingState()
        {
            LoadingStateChanged?.Invoke(this, EventArgs.Empty);
        }

        // ------------------------------------------------------------------
        //  Scroll / keyboard
        // ------------------------------------------------------------------
        private async void OnGridScroll(object? sender, ScrollEventArgs e)
        {
            if (e.ScrollOrientation != ScrollOrientation.VerticalScroll) return;
            await LoadMoreIfNearEndAsync();
        }

        private async void OnGridMouseWheel(object? sender, MouseEventArgs e)
        {
            // The wheel is applied after this event; check on the next message loop turn.
            await Task.Yield();
            await LoadMoreIfNearEndAsync();
        }

        private async void OnGridKeyDown(object? sender, KeyEventArgs e)
        {
            // Any key pressed inside the grid is a navigation made by the user.
            _userSelectedRow = true;

            // End / PageDown on (or near) the last loaded row loads the next chunk.
            if (e.KeyCode != Keys.PageDown && e.KeyCode != Keys.End) return;
            if (_grid.CurrentCell == null) return;
            if (_grid.CurrentCell.RowIndex < _rows.Count - LoadMoreThresholdRows) return;

            await LoadMoreIfNearEndAsync();
        }
    }
}
