using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.Expenses.
    ///
    /// Rules:
    ///  - every statement is parameterized (never string concatenation),
    ///  - every statement is scoped by the ClinicID passed by the BLL
    ///    (Session.ClinicID), so a clinic can never read, change or delete the
    ///    expenses of another clinic,
    ///  - the grid is paged by SQL Server (OFFSET / FETCH), never in memory,
    ///  - the total of the filtered range is computed by SQL Server (SUM).
    /// </summary>
    public static class ExpenseDAL
    {
        /// <summary>Columns of one expense row (with the joined creator name).</summary>
        private const string SelectColumns = @"
SELECT
    e.ExpenseID,
    e.ClinicID,
    e.ItemName,
    e.ExpenseDate,
    e.Amount,
    e.Description,
    e.CreatedBy,
    u.FullName AS CreatedByName
FROM dbo.Expenses e
INNER JOIN dbo.Users u ON u.UserID = e.CreatedBy";

        /// <summary>Filters shared by the page query, the count and the total.</summary>
        private const string FilterWhere = @"
WHERE e.ClinicID = @ClinicID
  AND (@DateFrom IS NULL OR e.ExpenseDate >= @DateFrom)
  AND (@DateTo   IS NULL OR e.ExpenseDate <= @DateTo)
  AND (@Search   IS NULL OR e.ItemName LIKE @Search)";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads one page of expenses of a clinic. Both date bounds and the
        /// item search are optional (null = no limit).
        /// </summary>
        public static async Task<PagedResult<Expense>> GetPageAsync(
            int clinicId,
            DateTime? dateFrom,
            DateTime? dateTo,
            string? search,
            int pageNumber,
            int pageSize)
        {
            int safePageSize = pageSize <= 0 ? 50 : Math.Min(pageSize, 500);
            int safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
            int offset = (safePageNumber - 1) * safePageSize;
            string? like = BuildLike(search);

            string countSql = "SELECT COUNT(*) FROM dbo.Expenses e" + FilterWhere;

            int totalCount = await Db.ExecuteScalarAsync<int>(
                countSql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            string pageSql = SelectColumns + FilterWhere + @"
ORDER BY e.ExpenseDate DESC, e.ExpenseID DESC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<Expense> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var expenses = new List<Expense>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        expenses.Add(Map(reader));
                    return expenses;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<Expense>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>
        /// Sum of the expenses matching the same filters as
        /// <see cref="GetPageAsync"/> (all pages, not only the current page).
        /// </summary>
        public static Task<decimal> GetTotalAsync(
            int clinicId,
            DateTime? dateFrom,
            DateTime? dateTo,
            string? search)
        {
            string sql = "SELECT ISNULL(SUM(e.Amount), 0) FROM dbo.Expenses e" + FilterWhere;

            return Db.ExecuteScalarAsync<decimal>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                DateParam("@DateFrom", dateFrom),
                DateParam("@DateTo", dateTo),
                Db.Param("@Search", SqlDbType.NVarChar, BuildLike(search)));
        }

        /// <summary>Loads one expense of the clinic (null when not found).</summary>
        public static Task<Expense?> GetByIdAsync(int clinicId, int expenseId)
        {
            const string sql = @"
WHERE e.ExpenseID = @ExpenseID
  AND e.ClinicID  = @ClinicID";

            return Db.ExecuteReaderAsync(
                SelectColumns + sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@ExpenseID", SqlDbType.Int, expenseId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts an expense and returns the new ExpenseID (0 on failure).</summary>
        public static Task<int> InsertAsync(Expense expense)
        {
            const string sql = @"
INSERT INTO dbo.Expenses (ClinicID, ItemName, ExpenseDate, Amount, Description, CreatedBy)
VALUES (@ClinicID, @ItemName, @ExpenseDate, @Amount, @Description, @CreatedBy);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            return Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, expense.ClinicID),
                Db.Param("@ItemName", SqlDbType.NVarChar, expense.ItemName),
                DateParam("@ExpenseDate", expense.ExpenseDate),
                MoneyParam("@Amount", expense.Amount),
                Db.Param("@Description", SqlDbType.NVarChar, (object?)expense.Description ?? DBNull.Value),
                Db.Param("@CreatedBy", SqlDbType.Int, expense.CreatedBy));
        }

        /// <summary>
        /// Updates an expense of the clinic. The WHERE clause contains the
        /// ClinicID, so a foreign expense can never be changed.
        /// Returns the number of affected rows (0 = not found / other clinic).
        /// </summary>
        public static Task<int> UpdateAsync(Expense expense)
        {
            const string sql = @"
UPDATE dbo.Expenses
SET ItemName    = @ItemName,
    ExpenseDate = @ExpenseDate,
    Amount      = @Amount,
    Description = @Description
WHERE ExpenseID = @ExpenseID
  AND ClinicID  = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ExpenseID", SqlDbType.Int, expense.ExpenseID),
                Db.Param("@ClinicID", SqlDbType.Int, expense.ClinicID),
                Db.Param("@ItemName", SqlDbType.NVarChar, expense.ItemName),
                DateParam("@ExpenseDate", expense.ExpenseDate),
                MoneyParam("@Amount", expense.Amount),
                Db.Param("@Description", SqlDbType.NVarChar, (object?)expense.Description ?? DBNull.Value));
        }

        /// <summary>
        /// Deletes an expense of the clinic (the table has no soft-delete
        /// column). Returns the number of affected rows.
        /// </summary>
        public static Task<int> DeleteAsync(int clinicId, int expenseId)
        {
            const string sql = @"
DELETE FROM dbo.Expenses
WHERE ExpenseID = @ExpenseID
  AND ClinicID  = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ExpenseID", SqlDbType.Int, expenseId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to an Expense.</summary>
        private static Expense Map(SqlDataReader reader)
        {
            int iDescription = reader.GetOrdinal("Description");
            int iCreatedByName = reader.GetOrdinal("CreatedByName");

            return new Expense
            {
                ExpenseID = reader.GetInt32(reader.GetOrdinal("ExpenseID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                ItemName = reader.GetString(reader.GetOrdinal("ItemName")),
                ExpenseDate = reader.GetDateTime(reader.GetOrdinal("ExpenseDate")),
                Amount = reader.GetDecimal(reader.GetOrdinal("Amount")),
                Description = reader.IsDBNull(iDescription) ? null : reader.GetString(iDescription),
                CreatedBy = reader.GetInt32(reader.GetOrdinal("CreatedBy")),
                CreatedByName = reader.IsDBNull(iCreatedByName) ? null : reader.GetString(iCreatedByName)
            };
        }

        /// <summary>Explicit DATE parameter: a nullable date must stay a DATE (not an NVARCHAR NULL).</summary>
        private static SqlParameter DateParam(string name, DateTime? value)
        {
            return new SqlParameter(name, SqlDbType.Date)
            {
                Value = value.HasValue ? value.Value.Date : DBNull.Value
            };
        }

        /// <summary>DECIMAL(18,2) parameter (explicit precision / scale, never a float).</summary>
        private static SqlParameter MoneyParam(string name, decimal value)
        {
            return new SqlParameter(name, SqlDbType.Decimal)
            {
                Precision = 18,
                Scale = 2,
                Value = value
            };
        }

        /// <summary>Builds a "%text%" LIKE pattern, or null when the search is empty.</summary>
        private static string? BuildLike(string? search)
        {
            if (string.IsNullOrWhiteSpace(search)) return null;
            return "%" + search.Trim() + "%";
        }
    }
}
