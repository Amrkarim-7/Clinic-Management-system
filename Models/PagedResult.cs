using System;
using System.Collections.Generic;

namespace ClinicManagement.Models
{
    /// <summary>
    /// Generic one-page result used by the grids (server-side paging).
    ///
    /// The DAL reads only <see cref="PageSize"/> rows from SQL Server, so a large
    /// table never has to be loaded into memory just to display one page.
    /// </summary>
    public sealed class PagedResult<T>
    {
        /// <summary>Rows of the requested page.</summary>
        public List<T> Items { get; init; } = new List<T>();

        /// <summary>Total number of rows matching the filter (all pages).</summary>
        public int TotalCount { get; init; }

        /// <summary>1-based number of the returned page.</summary>
        public int PageNumber { get; init; } = 1;

        /// <summary>Number of rows requested per page.</summary>
        public int PageSize { get; init; } = 50;

        /// <summary>Number of pages needed for <see cref="TotalCount"/> rows.</summary>
        public int TotalPages => PageSize <= 0
            ? 1
            : Math.Max(1, (TotalCount + PageSize - 1) / PageSize);

        public bool HasPrevious => PageNumber > 1;

        public bool HasNext => PageNumber < TotalPages;
    }
}
