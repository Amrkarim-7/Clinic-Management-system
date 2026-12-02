using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for dbo.EgyptianMedicines.
    ///
    /// The catalogue is GLOBAL (shared by every clinic, no ClinicID column by
    /// design), so these queries are not clinic-scoped. They are still fully
    /// parameterized, and every write is guarded by the BLL.
    /// </summary>
    public static class MedicineDAL
    {
        /// <summary>Column list of one medicine row (without the SELECT keyword).</summary>
        private const string ColumnList = @"
       MedicineID,
       TradeNameEn,
       TradeNameAr,
       ActiveIngredient,
       Form,
       Strength";

        /// <summary>Table of the catalogue.</summary>
        private const string FromClause = @"
FROM dbo.EgyptianMedicines";

        /// <summary>Full SELECT of one medicine row.</summary>
        private const string SelectColumns = "SELECT" + ColumnList + FromClause;

        /// <summary>Search / filter of the catalogue (both trade names + ingredient).</summary>
        private const string FilterWhere = @"
WHERE (@Search IS NULL
       OR TradeNameEn      LIKE @Search
       OR TradeNameAr      LIKE @Search
       OR ActiveIngredient LIKE @Search
       OR Form             LIKE @Search)";

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one page of the catalogue, filtered by a debounced search.</summary>
        public static async Task<PagedResult<Medicine>> GetPageAsync(
            string? search,
            int pageNumber,
            int pageSize)
        {
            int safePageSize = pageSize <= 0 ? 50 : Math.Min(pageSize, 500);
            int safePageNumber = pageNumber <= 0 ? 1 : pageNumber;
            int offset = (safePageNumber - 1) * safePageSize;
            string? like = BuildLike(search);

            int totalCount = await Db.ExecuteScalarAsync<int>(
                "SELECT COUNT(*) FROM dbo.EgyptianMedicines" + FilterWhere,
                Db.Param("@Search", SqlDbType.NVarChar, like)).ConfigureAwait(false);

            string pageSql = SelectColumns + FilterWhere + @"
ORDER BY TradeNameEn ASC, MedicineID ASC
OFFSET @Offset ROWS FETCH NEXT @PageSize ROWS ONLY";

            List<Medicine> items = await Db.ExecuteReaderAsync(
                pageSql,
                async reader =>
                {
                    var medicines = new List<Medicine>(safePageSize);
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        medicines.Add(Map(reader));
                    return medicines;
                },
                Db.Param("@Search", SqlDbType.NVarChar, like),
                Db.Param("@Offset", SqlDbType.Int, offset),
                Db.Param("@PageSize", SqlDbType.Int, safePageSize)).ConfigureAwait(false);

            return new PagedResult<Medicine>
            {
                Items = items,
                TotalCount = totalCount,
                PageNumber = safePageNumber,
                PageSize = safePageSize
            };
        }

        /// <summary>
        /// Autocomplete / lookup list of the catalogue (no paging, capped by
        /// <paramref name="take"/>). Searches the English name, the Arabic name,
        /// the active ingredient and the form.
        /// </summary>
        public static Task<List<Medicine>> SearchAsync(string? search, int take = 200)
        {
            string sql = @"
SELECT TOP (@Take)" + ColumnList + FromClause + FilterWhere + @"
ORDER BY TradeNameEn ASC, MedicineID ASC";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var medicines = new List<Medicine>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        medicines.Add(Map(reader));
                    return medicines;
                },
                Db.Param("@Take", SqlDbType.Int, take <= 0 ? 200 : Math.Min(take, 2000)),
                Db.Param("@Search", SqlDbType.NVarChar, BuildLike(search)));
        }

        /// <summary>Loads one medicine of the catalogue.</summary>
        public static Task<Medicine?> GetByIdAsync(int medicineId)
        {
            const string sql = @"
WHERE MedicineID = @MedicineID";

            return Db.ExecuteReaderAsync(
                SelectColumns + sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@MedicineID", SqlDbType.Int, medicineId));
        }

        /// <summary>
        /// Finds the catalogue entry of a typed medicine name (English or Arabic
        /// trade name, exact match first, then the closest LIKE match). Used by
        /// the allergy check to resolve the active ingredient of free text.
        /// </summary>
        public static async Task<Medicine?> FindByNameAsync(string? tradeName)
        {
            if (string.IsNullOrWhiteSpace(tradeName)) return null;

            string name = tradeName.Trim();

            const string exactSql = @"
WHERE TradeNameEn = @Name
   OR TradeNameAr = @Name
ORDER BY MedicineID ASC";

            Medicine? exact = await Db.ExecuteReaderAsync(
                "SELECT TOP (1)" + ColumnList + FromClause + exactSql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@Name", SqlDbType.NVarChar, name)).ConfigureAwait(false);

            if (exact != null) return exact;

            const string likeSql = @"
WHERE TradeNameEn LIKE @Search
   OR TradeNameAr LIKE @Search
ORDER BY LEN(TradeNameEn) ASC, MedicineID ASC";

            return await Db.ExecuteReaderAsync(
                "SELECT TOP (1)" + ColumnList + FromClause + likeSql,
                async reader => await reader.ReadAsync().ConfigureAwait(false) ? Map(reader) : null,
                Db.Param("@Search", SqlDbType.NVarChar, "%" + name + "%")).ConfigureAwait(false);
        }

        /// <summary>True when another catalogue row already uses the English trade name.</summary>
        public static async Task<bool> NameExistsAsync(string tradeNameEn, int? excludeMedicineId = null)
        {
            const string sql = @"
SELECT COUNT(*)
FROM dbo.EgyptianMedicines
WHERE TradeNameEn = @TradeNameEn
  AND (@ExcludeMedicineID IS NULL OR MedicineID <> @ExcludeMedicineID)";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@TradeNameEn", SqlDbType.NVarChar, tradeNameEn),
                Db.ParamInt("@ExcludeMedicineID", excludeMedicineId)).ConfigureAwait(false);

            return count > 0;
        }

        /// <summary>Total number of medicines of the catalogue.</summary>
        public static Task<int> CountAsync()
        {
            return Db.ExecuteScalarAsync<int>("SELECT COUNT(*) FROM dbo.EgyptianMedicines");
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts a medicine and returns the new MedicineID.</summary>
        public static async Task<int> InsertAsync(Medicine medicine)
        {
            if (medicine == null) throw new ArgumentNullException(nameof(medicine));

            const string sql = @"
INSERT INTO dbo.EgyptianMedicines
    (TradeNameEn, TradeNameAr, ActiveIngredient, Form, Strength)
VALUES
    (@TradeNameEn, @TradeNameAr, @ActiveIngredient, @Form, @Strength);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            return await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@TradeNameEn", SqlDbType.NVarChar, medicine.TradeNameEn),
                Db.Param("@TradeNameAr", SqlDbType.NVarChar, medicine.TradeNameAr),
                Db.Param("@ActiveIngredient", SqlDbType.NVarChar, Clean(medicine.ActiveIngredient)),
                Db.Param("@Form", SqlDbType.NVarChar, Clean(medicine.Form)),
                Db.Param("@Strength", SqlDbType.NVarChar, Clean(medicine.Strength))).ConfigureAwait(false);
        }

        /// <summary>Updates a medicine of the catalogue.</summary>
        public static Task<int> UpdateAsync(Medicine medicine)
        {
            if (medicine == null) throw new ArgumentNullException(nameof(medicine));

            const string sql = @"
UPDATE dbo.EgyptianMedicines
SET TradeNameEn      = @TradeNameEn,
    TradeNameAr      = @TradeNameAr,
    ActiveIngredient = @ActiveIngredient,
    Form             = @Form,
    Strength         = @Strength
WHERE MedicineID = @MedicineID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@MedicineID", SqlDbType.Int, medicine.MedicineID),
                Db.Param("@TradeNameEn", SqlDbType.NVarChar, medicine.TradeNameEn),
                Db.Param("@TradeNameAr", SqlDbType.NVarChar, medicine.TradeNameAr),
                Db.Param("@ActiveIngredient", SqlDbType.NVarChar, Clean(medicine.ActiveIngredient)),
                Db.Param("@Form", SqlDbType.NVarChar, Clean(medicine.Form)),
                Db.Param("@Strength", SqlDbType.NVarChar, Clean(medicine.Strength)));
        }

        /// <summary>
        /// Deletes one medicine of the catalogue. Prescriptions keep their
        /// medicine TEXT (PrescriptionItems.MedicineName), so history is intact.
        /// </summary>
        public static Task<int> DeleteAsync(int medicineId)
        {
            const string sql = @"
DELETE FROM dbo.EgyptianMedicines
WHERE MedicineID = @MedicineID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@MedicineID", SqlDbType.Int, medicineId));
        }

        // ------------------------------------------------------------------
        //  Mapping / helpers
        // ------------------------------------------------------------------
        /// <summary>Maps the current row of <see cref="SelectColumns"/> to a Medicine.</summary>
        private static Medicine Map(SqlDataReader reader)
        {
            int iNameAr = reader.GetOrdinal("TradeNameAr");
            int iIngredient = reader.GetOrdinal("ActiveIngredient");
            int iForm = reader.GetOrdinal("Form");
            int iStrength = reader.GetOrdinal("Strength");

            return new Medicine
            {
                MedicineID = reader.GetInt32(reader.GetOrdinal("MedicineID")),
                TradeNameEn = reader.GetString(reader.GetOrdinal("TradeNameEn")),
                TradeNameAr = reader.IsDBNull(iNameAr) ? string.Empty : reader.GetString(iNameAr),
                ActiveIngredient = reader.IsDBNull(iIngredient) ? null : reader.GetString(iIngredient),
                Form = reader.IsDBNull(iForm) ? null : reader.GetString(iForm),
                Strength = reader.IsDBNull(iStrength) ? null : reader.GetString(iStrength)
            };
        }

        /// <summary>Empty optional text is stored as NULL instead of an empty string.</summary>
        private static object? Clean(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
        }

        /// <summary>Builds a "%text%" LIKE pattern, or null when the search is empty.</summary>
        private static string? BuildLike(string? search)
        {
            if (string.IsNullOrWhiteSpace(search)) return null;
            return "%" + search.Trim() + "%";
        }
    }
}
