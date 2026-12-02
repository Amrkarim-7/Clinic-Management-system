using System;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Expenses module (Doctor / SuperAdmin only).
    ///
    ///  - the clinic always comes from <see cref="Session.ClinicID"/> (never from
    ///    the UI) and the creator from the logged-in user,
    ///  - validation: item name required (<= 150), amount &gt; 0 and
    ///    &lt;= 1,000,000, description &lt;= 255, date not in the future,
    ///  - permissions: <see cref="Permission.ExpensesView"/> for the list and the
    ///    total, <see cref="Permission.ExpensesManage"/> for add / edit / delete,
    ///  - every change is written to the audit log (best effort).
    ///
    /// The BLL never shows a message box: it returns a <see cref="ServiceResult"/>
    /// and the screen decides how to present it.
    /// </summary>
    public static class ExpenseBLL
    {
        /// <summary>Rows per page of the expenses grid (server-side paging).</summary>
        public const int PageSize = 50;

        /// <summary>Maximum length of Expenses.ItemName (NVARCHAR(150)).</summary>
        public const int MaxItemNameLength = 150;

        /// <summary>Maximum length of Expenses.Description (NVARCHAR(255)).</summary>
        public const int MaxDescriptionLength = 255;

        /// <summary>Upper sanity limit of one expense amount.</summary>
        public const decimal MaxAmount = 1_000_000m;

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one page of expenses with the optional filters.</summary>
        public static async Task<ServiceResult<PagedResult<Expense>>> GetPageAsync(
            DateTime? dateFrom,
            DateTime? dateTo,
            string? search,
            int pageNumber)
        {
            if (!PermissionService.CurrentUserCan(Permission.ExpensesView))
                return ServiceResult<PagedResult<Expense>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PagedResult<Expense>>.ErrorKey("expenses.noClinic");

            try
            {
                (DateTime? from, DateTime? to) = NormalizeRange(dateFrom, dateTo);

                PagedResult<Expense> page = await ExpenseDAL
                    .GetPageAsync(clinicId, from, to, search, pageNumber, PageSize)
                    .ConfigureAwait(false);

                return ServiceResult<PagedResult<Expense>>.FromData(page);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the expenses page.", ex);
                return ServiceResult<PagedResult<Expense>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Sum of the expenses of the selected period (all pages).</summary>
        public static async Task<ServiceResult<decimal>> GetTotalAsync(
            DateTime? dateFrom,
            DateTime? dateTo,
            string? search)
        {
            if (!PermissionService.CurrentUserCan(Permission.ExpensesView))
                return ServiceResult<decimal>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<decimal>.ErrorKey("expenses.noClinic");

            try
            {
                (DateTime? from, DateTime? to) = NormalizeRange(dateFrom, dateTo);

                decimal total = await ExpenseDAL
                    .GetTotalAsync(clinicId, from, to, search)
                    .ConfigureAwait(false);

                return ServiceResult<decimal>.FromData(total);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not compute the expenses total.", ex);
                return ServiceResult<decimal>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one expense of the current clinic.</summary>
        public static async Task<ServiceResult<Expense>> GetByIdAsync(int expenseId)
        {
            if (!PermissionService.CurrentUserCan(Permission.ExpensesView))
                return ServiceResult<Expense>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Expense>.ErrorKey("expenses.noClinic");

            try
            {
                Expense? expense = await ExpenseDAL.GetByIdAsync(clinicId, expenseId).ConfigureAwait(false);

                return expense == null
                    ? ServiceResult<Expense>.ErrorKey("msg.notFound")
                    : ServiceResult<Expense>.FromData(expense);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load expense " + expenseId + ".", ex);
                return ServiceResult<Expense>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Creates an expense for the clinic of the session.</summary>
        public static async Task<ServiceResult<Expense>> CreateAsync(Expense expense)
        {
            if (!PermissionService.CurrentUserCan(Permission.ExpensesManage))
                return ServiceResult<Expense>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Expense>.ErrorKey("expenses.noClinic");

            if (Session.CurrentUser == null)
                return ServiceResult<Expense>.ErrorKey("msg.noPermission");

            // The clinic / creator always come from the session, never from the UI.
            expense.ClinicID = clinicId;
            expense.CreatedBy = Session.CurrentUser.UserID;
            Normalize(expense);

            ServiceResult validation = Validate(expense);
            if (!validation.Success)
                return ServiceResult<Expense>.Error(validation.Message);

            try
            {
                int newId = await ExpenseDAL.InsertAsync(expense).ConfigureAwait(false);
                if (newId <= 0)
                    return ServiceResult<Expense>.ErrorKey("msg.operationFailed");

                expense.ExpenseID = newId;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionExpenseCreated,
                    "Expense " + newId + " '" + expense.ItemName + "' on " +
                    expense.ExpenseDate.ToString("yyyy-MM-dd") + " for " +
                    expense.Amount.ToString("0.00") + ".",
                    tableName: "Expenses",
                    recordId: newId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult<Expense>.FromData(expense, L.T("expenses.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not create an expense.", ex);
                return ServiceResult<Expense>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Updates an expense of the clinic.</summary>
        public static async Task<ServiceResult> UpdateAsync(Expense expense)
        {
            if (!PermissionService.CurrentUserCan(Permission.ExpensesManage))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("expenses.noClinic");

            if (expense.ExpenseID <= 0)
                return ServiceResult.FailKey("msg.notFound");

            Normalize(expense);

            ServiceResult validation = Validate(expense);
            if (!validation.Success)
                return validation;

            try
            {
                Expense? existing = await ExpenseDAL.GetByIdAsync(clinicId, expense.ExpenseID).ConfigureAwait(false);
                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                int affected = await ExpenseDAL.UpdateAsync(expense).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionExpenseUpdated,
                    "Expense " + expense.ExpenseID + " '" + expense.ItemName + "' updated to " +
                    expense.ExpenseDate.ToString("yyyy-MM-dd") + " / " +
                    expense.Amount.ToString("0.00") + ".",
                    tableName: "Expenses",
                    recordId: expense.ExpenseID,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("expenses.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not update expense " + expense.ExpenseID + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        /// <summary>Deletes an expense of the clinic.</summary>
        public static async Task<ServiceResult> DeleteAsync(int expenseId)
        {
            if (!PermissionService.CurrentUserCan(Permission.ExpensesManage))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("expenses.noClinic");

            if (expenseId <= 0)
                return ServiceResult.FailKey("msg.notFound");

            try
            {
                Expense? existing = await ExpenseDAL.GetByIdAsync(clinicId, expenseId).ConfigureAwait(false);
                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                int affected = await ExpenseDAL.DeleteAsync(clinicId, expenseId).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionExpenseDeleted,
                    "Expense " + expenseId + " '" + existing.ItemName + "' (" +
                    existing.ExpenseDate.ToString("yyyy-MM-dd") + ", " +
                    existing.Amount.ToString("0.00") + ") deleted.",
                    tableName: "Expenses",
                    recordId: expenseId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("expenses.deleted"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not delete expense " + expenseId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation / helpers
        // ------------------------------------------------------------------
        /// <summary>Validates the fields of an expense (also used inline by the dialog).</summary>
        public static ServiceResult Validate(Expense expense)
        {
            if (expense == null)
                return ServiceResult.FailKey("msg.error");

            string itemName = (expense.ItemName ?? string.Empty).Trim();

            if (itemName.Length == 0)
                return ServiceResult.FailKey("expenses.validation.itemRequired");

            if (itemName.Length > MaxItemNameLength)
                return ServiceResult.Fail(L.T("expenses.validation.itemTooLong", MaxItemNameLength));

            if (expense.Amount <= 0m)
                return ServiceResult.FailKey("expenses.validation.amountPositive");

            if (expense.Amount > MaxAmount)
                return ServiceResult.Fail(L.T("expenses.validation.amountTooLarge", MaxAmount.ToString("N2")));

            if (expense.ExpenseDate.Date > DateTime.Today)
                return ServiceResult.FailKey("expenses.validation.dateFuture");

            if (!string.IsNullOrEmpty(expense.Description) &&
                expense.Description!.Length > MaxDescriptionLength)
            {
                return ServiceResult.Fail(L.T("validation.maxLength", MaxDescriptionLength));
            }

            return ServiceResult.Ok();
        }

        /// <summary>Rounds the amount to the two decimals of DECIMAL(18,2) and trims the texts.</summary>
        public static void Normalize(Expense expense)
        {
            if (expense == null) return;

            expense.ItemName = (expense.ItemName ?? string.Empty).Trim();
            expense.Description = string.IsNullOrWhiteSpace(expense.Description)
                ? null
                : expense.Description.Trim();
            expense.Amount = Math.Round(expense.Amount, 2, MidpointRounding.AwayFromZero);
            expense.ExpenseDate = expense.ExpenseDate.Date;
        }

        /// <summary>Clinic of the current session (false for a SuperAdmin).</summary>
        private static bool TryGetClinicId(out int clinicId)
        {
            clinicId = Session.ClinicID ?? 0;
            return clinicId > 0;
        }

        /// <summary>Swaps an inverted date range so the query always makes sense.</summary>
        private static (DateTime? From, DateTime? To) NormalizeRange(DateTime? dateFrom, DateTime? dateTo)
        {
            DateTime? from = dateFrom?.Date;
            DateTime? to = dateTo?.Date;

            if (from.HasValue && to.HasValue && from.Value > to.Value)
                return (to, from);

            return (from, to);
        }
    }
}
