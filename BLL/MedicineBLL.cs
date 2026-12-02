using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the medicine dictionary (dbo.EgyptianMedicines).
    ///
    /// The catalogue is global (shared by every clinic) and has no ClinicID,
    /// so no clinic scope is applied. Reads need <see cref="Permission.MedicinesView"/>,
    /// writes need <see cref="Permission.MedicinesManage"/> (Doctor / SuperAdmin).
    /// </summary>
    public static class MedicineBLL
    {
        /// <summary>Rows per page of the medicines grid.</summary>
        public const int PageSize = 50;

        /// <summary>Maximum number of rows returned by the autocomplete search.</summary>
        public const int AutocompleteTake = 500;

        public const int MaxTradeNameLength = 150;
        public const int MaxIngredientLength = 150;
        public const int MaxFormLength = 50;
        public const int MaxStrengthLength = 50;

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one page of the catalogue with an optional search.</summary>
        public static async Task<ServiceResult<PagedResult<Medicine>>> GetPageAsync(string? search, int pageNumber)
        {
            if (!PermissionService.CurrentUserCan(Permission.MedicinesView))
                return ServiceResult<PagedResult<Medicine>>.ErrorKey("msg.noPermission");

            try
            {
                PagedResult<Medicine> page = await MedicineDAL
                    .GetPageAsync(search, pageNumber, PageSize)
                    .ConfigureAwait(false);

                return ServiceResult<PagedResult<Medicine>>.FromData(page);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the medicines page.", ex);
                return ServiceResult<PagedResult<Medicine>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Autocomplete list of the catalogue (English + Arabic names).</summary>
        public static async Task<ServiceResult<List<Medicine>>> SearchAsync(
            string? search,
            int take = AutocompleteTake)
        {
            if (!PermissionService.CurrentUserCan(Permission.MedicinesView))
                return ServiceResult<List<Medicine>>.ErrorKey("msg.noPermission");

            try
            {
                List<Medicine> medicines = await MedicineDAL
                    .SearchAsync(search, take)
                    .ConfigureAwait(false);

                return ServiceResult<List<Medicine>>.FromData(medicines);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not search the medicines.", ex);
                return ServiceResult<List<Medicine>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one medicine of the catalogue.</summary>
        public static async Task<ServiceResult<Medicine>> GetByIdAsync(int medicineId)
        {
            if (!PermissionService.CurrentUserCan(Permission.MedicinesView))
                return ServiceResult<Medicine>.ErrorKey("msg.noPermission");

            try
            {
                Medicine? medicine = await MedicineDAL.GetByIdAsync(medicineId).ConfigureAwait(false);

                return medicine == null
                    ? ServiceResult<Medicine>.ErrorKey("msg.notFound")
                    : ServiceResult<Medicine>.FromData(medicine);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load medicine " + medicineId + ".", ex);
                return ServiceResult<Medicine>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Writes
        // ------------------------------------------------------------------
        /// <summary>Inserts or updates a medicine (MedicineID &lt;= 0 = insert).</summary>
        public static async Task<ServiceResult<Medicine>> SaveAsync(Medicine medicine)
        {
            if (medicine == null) return ServiceResult<Medicine>.ErrorKey("msg.invalidInput");

            if (!PermissionService.CurrentUserCan(Permission.MedicinesManage))
                return ServiceResult<Medicine>.ErrorKey("msg.noPermission");

            ServiceResult validation = Validate(medicine);
            if (!validation.Success)
                return ServiceResult<Medicine>.Error(validation.Message);

            try
            {
                medicine.TradeNameEn = medicine.TradeNameEn.Trim();
                medicine.TradeNameAr = (medicine.TradeNameAr ?? string.Empty).Trim();

                // The English trade name identifies a product of the catalogue.
                bool exists = await MedicineDAL
                    .NameExistsAsync(medicine.TradeNameEn, medicine.MedicineID > 0 ? medicine.MedicineID : null)
                    .ConfigureAwait(false);

                if (exists)
                    return ServiceResult<Medicine>.ErrorKey("medicines.validation.duplicateName");

                if (medicine.MedicineID > 0)
                {
                    int affected = await MedicineDAL.UpdateAsync(medicine).ConfigureAwait(false);
                    if (affected == 0)
                        return ServiceResult<Medicine>.ErrorKey("msg.notFound");

                    await AuditBLL.LogAsync(
                        AuditBLL.ActionMedicineUpdated,
                        "Medicine " + medicine.MedicineID + " updated: " + medicine.TradeNameEn +
                        " / " + medicine.TradeNameAr + ".",
                        tableName: "EgyptianMedicines",
                        recordId: medicine.MedicineID).ConfigureAwait(false);

                    return ServiceResult<Medicine>.FromData(medicine, L.T("medicines.saved"));
                }

                int newId = await MedicineDAL.InsertAsync(medicine).ConfigureAwait(false);
                if (newId <= 0)
                    return ServiceResult<Medicine>.ErrorKey("msg.operationFailed");

                medicine.MedicineID = newId;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionMedicineCreated,
                    "Medicine " + newId + " created: " + medicine.TradeNameEn + " / " + medicine.TradeNameAr + ".",
                    tableName: "EgyptianMedicines",
                    recordId: newId).ConfigureAwait(false);

                return ServiceResult<Medicine>.FromData(medicine, L.T("medicines.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the medicine '" + medicine.TradeNameEn + "'.", ex);
                return ServiceResult<Medicine>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Deletes a medicine of the catalogue (Doctor / SuperAdmin).</summary>
        public static async Task<ServiceResult> DeleteAsync(int medicineId)
        {
            if (!PermissionService.CurrentUserCan(Permission.MedicinesManage))
                return ServiceResult.FailKey("msg.noPermission");

            try
            {
                Medicine? medicine = await MedicineDAL.GetByIdAsync(medicineId).ConfigureAwait(false);
                if (medicine == null)
                    return ServiceResult.FailKey("msg.notFound");

                int affected = await MedicineDAL.DeleteAsync(medicineId).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionMedicineDeleted,
                    "Medicine " + medicineId + " deleted: " + medicine.TradeNameEn + " / " + medicine.TradeNameAr + ".",
                    tableName: "EgyptianMedicines",
                    recordId: medicineId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("medicines.deleted"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not delete medicine " + medicineId + ".", ex);
                return ServiceResult.FailKey("msg.deleteFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation
        // ------------------------------------------------------------------
        /// <summary>Validates the fields of a medicine (localized messages).</summary>
        public static ServiceResult Validate(Medicine medicine)
        {
            if (medicine == null) return ServiceResult.FailKey("msg.invalidInput");

            if (string.IsNullOrWhiteSpace(medicine.TradeNameEn))
                return ServiceResult.FailKey("medicines.validation.nameRequired");

            if (medicine.TradeNameEn.Trim().Length > MaxTradeNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxTradeNameLength));

            if (!string.IsNullOrWhiteSpace(medicine.TradeNameAr) &&
                medicine.TradeNameAr.Trim().Length > MaxTradeNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxTradeNameLength));

            if (!string.IsNullOrWhiteSpace(medicine.ActiveIngredient) &&
                medicine.ActiveIngredient.Trim().Length > MaxIngredientLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxIngredientLength));

            if (!string.IsNullOrWhiteSpace(medicine.Form) &&
                medicine.Form.Trim().Length > MaxFormLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxFormLength));

            if (!string.IsNullOrWhiteSpace(medicine.Strength) &&
                medicine.Strength.Trim().Length > MaxStrengthLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxStrengthLength));

            return ServiceResult.Ok();
        }
    }
}
