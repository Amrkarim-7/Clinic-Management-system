using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules for the clinics administration screen (SuperAdmin only).
    ///
    /// Rules:
    ///  - the name is required, unique and at most 150 characters,
    ///  - a clinic that still has users cannot be hard-deleted (we only deactivate),
    ///  - the last active clinic can never be deactivated,
    ///  - every change is written to the audit log.
    /// </summary>
    public static class ClinicBLL
    {
        /// <summary>Maximum length of Clinics.ClinicName.</summary>
        public const int MaxNameLength = 150;

        /// <summary>Maximum length of Clinics.Address.</summary>
        public const int MaxAddressLength = 255;

        /// <summary>Maximum length of Clinics.Phone.</summary>
        public const int MaxPhoneLength = 30;

        /// <summary>All clinics (optionally filtered by a text search).</summary>
        public static async Task<ServiceResult<List<Clinic>>> GetAllAsync(string? search = null)
        {
            if (!PermissionService.CurrentUserCan(Permission.ClinicsView))
                return ServiceResult<List<Clinic>>.ErrorKey("msg.noPermission");

            try
            {
                List<Clinic> clinics = await ClinicDAL.GetAllAsync(true, search).ConfigureAwait(false);
                return ServiceResult<List<Clinic>>.FromData(clinics);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the clinics.", ex);
                return ServiceResult<List<Clinic>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one clinic by id.</summary>
        public static async Task<ServiceResult<Clinic>> GetByIdAsync(int clinicId)
        {
            if (!PermissionService.CurrentUserCan(Permission.ClinicsView))
                return ServiceResult<Clinic>.ErrorKey("msg.noPermission");

            try
            {
                Clinic? clinic = await ClinicDAL.GetByIdAsync(clinicId).ConfigureAwait(false);
                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Inserts (ClinicID = 0) or updates a clinic after validating it.
        /// </summary>
        public static async Task<ServiceResult<Clinic>> SaveAsync(Clinic clinic)
        {
            if (clinic == null) throw new ArgumentNullException(nameof(clinic));

            if (!PermissionService.CurrentUserCan(Permission.ClinicsManage))
                return ServiceResult<Clinic>.ErrorKey("msg.noPermission");

            ServiceResult validation = Validate(clinic);
            if (!validation.Success)
                return ServiceResult<Clinic>.Error(validation.Message);

            try
            {
                clinic.ClinicName = clinic.ClinicName.Trim();
                clinic.Address = Normalize(clinic.Address);
                clinic.Phone = Normalize(clinic.Phone);
                clinic.LogoPath = Normalize(clinic.LogoPath);

                int? excludeId = clinic.ClinicID > 0 ? clinic.ClinicID : null;
                if (await ClinicDAL.NameExistsAsync(clinic.ClinicName, excludeId).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("clinics.validation.nameExists");

                bool isNew = clinic.ClinicID <= 0;

                if (isNew)
                {
                    clinic.ClinicID = await ClinicDAL.InsertAsync(clinic).ConfigureAwait(false);
                }
                else
                {
                    // Never allow deactivating the last active clinic through an edit.
                    if (!clinic.IsActive)
                    {
                        ServiceResult deactivate = await CheckLastActiveClinicAsync(clinic.ClinicID).ConfigureAwait(false);
                        if (!deactivate.Success)
                            return ServiceResult<Clinic>.Error(deactivate.Message);
                    }

                    int affected = await ClinicDAL.UpdateAsync(clinic).ConfigureAwait(false);
                    if (affected == 0)
                        return ServiceResult<Clinic>.ErrorKey("msg.notFound");
                }

                await AuditBLL.LogAsync(
                    isNew ? AuditBLL.ActionClinicCreated : AuditBLL.ActionClinicUpdated,
                    "Clinic '" + clinic.ClinicName + "' " + (isNew ? "created" : "updated") + ".",
                    tableName: "Clinics",
                    recordId: clinic.ClinicID,
                    clinicId: clinic.ClinicID).ConfigureAwait(false);

                return ServiceResult<Clinic>.FromData(clinic, L.T("clinics.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the clinic.", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Activates or deactivates a clinic.</summary>
        public static async Task<ServiceResult> SetActiveAsync(int clinicId, bool isActive)
        {
            if (!PermissionService.CurrentUserCan(Permission.ClinicsManage))
                return ServiceResult.FailKey("msg.noPermission");

            try
            {
                Clinic? clinic = await ClinicDAL.GetByIdAsync(clinicId).ConfigureAwait(false);
                if (clinic == null)
                    return ServiceResult.FailKey("msg.notFound");

                if (!isActive)
                {
                    ServiceResult lastActive = await CheckLastActiveClinicAsync(clinicId).ConfigureAwait(false);
                    if (!lastActive.Success)
                        return lastActive;
                }

                await ClinicDAL.SetActiveAsync(clinicId, isActive).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    isActive ? AuditBLL.ActionClinicActivated : AuditBLL.ActionClinicDeactivated,
                    "Clinic '" + clinic.ClinicName + "' " + (isActive ? "activated" : "deactivated") + ".",
                    tableName: "Clinics",
                    recordId: clinicId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T(isActive ? "clinics.activated" : "clinics.deactivated"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not change the clinic state.", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        /// <summary>Number of user accounts attached to a clinic (shown before deactivation).</summary>
        public static async Task<int> CountUsersAsync(int clinicId)
        {
            try
            {
                return await ClinicDAL.CountUsersAsync(clinicId).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not count the users of clinic " + clinicId + ".", ex);
                return 0;
            }
        }

        // ------------------------------------------------------------------
        //  Validation
        // ------------------------------------------------------------------
        /// <summary>Validates the clinic fields (localized messages).</summary>
        public static ServiceResult Validate(Clinic clinic)
        {
            if (clinic == null) return ServiceResult.FailKey("msg.invalidInput");

            string name = (clinic.ClinicName ?? string.Empty).Trim();
            if (name.Length == 0)
                return ServiceResult.FailKey("clinics.validation.nameRequired");

            if (name.Length > MaxNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxNameLength));

            if (!string.IsNullOrEmpty(clinic.Address) && clinic.Address.Trim().Length > MaxAddressLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxAddressLength));

            if (!string.IsNullOrEmpty(clinic.Phone) && clinic.Phone.Trim().Length > MaxPhoneLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxPhoneLength));

            return ServiceResult.Ok();
        }

        /// <summary>Fails when the clinic is the only active one.</summary>
        private static async Task<ServiceResult> CheckLastActiveClinicAsync(int clinicId)
        {
            Clinic? clinic = await ClinicDAL.GetByIdAsync(clinicId).ConfigureAwait(false);
            if (clinic == null || !clinic.IsActive)
                return ServiceResult.Ok();

            int active = await ClinicDAL.CountActiveAsync().ConfigureAwait(false);
            return active <= 1
                ? ServiceResult.FailKey("clinics.cannotDeactivateLast")
                : ServiceResult.Ok();
        }

        /// <summary>Trims a nullable text field and turns empty strings into NULL.</summary>
        private static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim();
        }
    }
}
