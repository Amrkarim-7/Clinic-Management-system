using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Patients module.
    ///
    ///  - the clinic always comes from <see cref="Session.ClinicID"/> (never from
    ///    the UI), so a clinic can never read or write another clinic's patients,
    ///  - validation: required fields, Egyptian phone format (01xxxxxxxxx),
    ///    realistic height / weight ranges and a realistic date of birth,
    ///  - soft delete is restricted by <see cref="Permission.PatientsDelete"/>
    ///    (Doctor / SuperAdmin only — the Receptionist has no such permission),
    ///  - every add / edit / delete is written to the audit log,
    ///  - the patient profile is read-only and hides prescription / file details
    ///    from roles that are not allowed to see them.
    /// </summary>
    public static class PatientBLL
    {
        /// <summary>Rows per page of the patients grid (server-side paging).</summary>
        public const int PageSize = 50;

        /// <summary>Maximum length of Patients.FullName.</summary>
        public const int MaxNameLength = 150;

        /// <summary>Maximum length of Patients.Address.</summary>
        public const int MaxAddressLength = 255;

        // Realistic human measurements (the database only enforces > 0).
        public const decimal MinHeightCm = 30m;
        public const decimal MaxHeightCm = 250m;
        public const decimal MinWeightKg = 1m;
        public const decimal MaxWeightKg = 300m;

        /// <summary>Oldest realistic age (a patient cannot be older than this).</summary>
        public const int MaxAgeYears = 120;

        /// <summary>Egyptian mobile numbers have exactly 11 digits (01xxxxxxxxx).</summary>
        public const int MaxPhoneDigits = 11;

        /// <summary>Egyptian mobile phone: exactly 11 digits starting with 01.</summary>
        private static readonly Regex EgyptianPhone = new Regex(@"^01[0-9]{9}$", RegexOptions.Compiled);

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one page of the patients of the current clinic.</summary>
        public static async Task<ServiceResult<PagedResult<Patient>>> GetPageAsync(string? search, int pageNumber)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientsView))
                return ServiceResult<PagedResult<Patient>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PagedResult<Patient>>.ErrorKey("patients.noClinic");

            try
            {
                PagedResult<Patient> page = await PatientDAL
                    .GetPageAsync(clinicId, search, pageNumber, PageSize)
                    .ConfigureAwait(false);

                return ServiceResult<PagedResult<Patient>>.FromData(page);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the patients page.", ex);
                return ServiceResult<PagedResult<Patient>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one patient of the current clinic.</summary>
        public static async Task<ServiceResult<Patient>> GetByIdAsync(int patientId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientsView))
                return ServiceResult<Patient>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Patient>.ErrorKey("patients.noClinic");

            try
            {
                Patient? patient = await PatientDAL.GetByIdAsync(clinicId, patientId).ConfigureAwait(false);
                if (patient == null)
                    return ServiceResult<Patient>.ErrorKey("msg.notFound");

                return ServiceResult<Patient>.FromData(patient);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load patient " + patientId + ".", ex);
                return ServiceResult<Patient>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Patients of the current clinic that already use this phone number.
        /// The UI asks the user to confirm before saving a duplicate.
        /// </summary>
        public static async Task<ServiceResult<List<Patient>>> FindByPhoneAsync(
            string? phone,
            int? excludePatientId = null)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientsView))
                return ServiceResult<List<Patient>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<Patient>>.ErrorKey("patients.noClinic");

            string normalized = (phone ?? string.Empty).Trim();
            if (normalized.Length == 0)
                return ServiceResult<List<Patient>>.FromData(new List<Patient>());

            try
            {
                List<Patient> patients = await PatientDAL
                    .GetByPhoneAsync(clinicId, normalized, excludePatientId)
                    .ConfigureAwait(false);

                return ServiceResult<List<Patient>>.FromData(patients);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not check the phone number uniqueness.", ex);
                return ServiceResult<List<Patient>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Create / update / delete
        // ------------------------------------------------------------------
        /// <summary>Registers a new patient in the current clinic.</summary>
        public static async Task<ServiceResult<Patient>> CreateAsync(Patient patient)
        {
            if (patient == null) throw new ArgumentNullException(nameof(patient));

            if (!PermissionService.CurrentUserCan(Permission.PatientsCreate))
                return ServiceResult<Patient>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Patient>.ErrorKey("patients.noClinic");

            ServiceResult validation = Validate(patient);
            if (!validation.Success)
                return ServiceResult<Patient>.Error(validation.Message);

            try
            {
                Normalize(patient);
                patient.ClinicID = clinicId;
                patient.PatientID = 0;
                patient.IsDeleted = false;

                int newId = await PatientDAL.InsertAsync(patient).ConfigureAwait(false);
                patient.PatientID = newId;

                // Read the row back so CreatedDate and decimal precision are the
                // database values (never a value guessed by the UI).
                Patient? saved = await PatientDAL.GetByIdAsync(clinicId, newId).ConfigureAwait(false);
                if (saved != null)
                    patient = saved;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientCreated,
                    "Patient '" + patient.FullName + "' created (ID " + patient.PatientID + ").",
                    tableName: "Patients",
                    recordId: patient.PatientID,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult<Patient>.FromData(patient, L.T("patients.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not create the patient.", ex);
                return ServiceResult<Patient>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Updates an existing patient of the current clinic.</summary>
        public static async Task<ServiceResult> UpdateAsync(Patient patient)
        {
            if (patient == null) throw new ArgumentNullException(nameof(patient));

            if (!PermissionService.CurrentUserCan(Permission.PatientsEdit))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("patients.noClinic");

            ServiceResult validation = Validate(patient);
            if (!validation.Success)
                return ServiceResult.Fail(validation.Message);

            try
            {
                Patient? existing = await PatientDAL.GetByIdAsync(clinicId, patient.PatientID).ConfigureAwait(false);
                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                Normalize(patient);
                patient.ClinicID = clinicId;
                patient.IsDeleted = false;

                int affected = await PatientDAL.UpdateAsync(patient).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientUpdated,
                    "Patient '" + patient.FullName + "' updated (ID " + patient.PatientID + ").",
                    tableName: "Patients",
                    recordId: patient.PatientID,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("patients.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not update patient " + patient.PatientID + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Soft-deletes a patient. Only a role with
        /// <see cref="Permission.PatientsDelete"/> may do this (Doctor / SuperAdmin).
        /// </summary>
        public static async Task<ServiceResult> DeleteAsync(int patientId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientsDelete))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("patients.noClinic");

            try
            {
                Patient? existing = await PatientDAL.GetByIdAsync(clinicId, patientId).ConfigureAwait(false);
                if (existing == null)
                    return ServiceResult.FailKey("msg.notFound");

                int affected = await PatientDAL.SoftDeleteAsync(clinicId, patientId).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientDeleted,
                    "Patient '" + existing.FullName + "' soft-deleted (ID " + patientId + ").",
                    tableName: "Patients",
                    recordId: patientId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("patients.deleted"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not delete patient " + patientId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Patient profile (read-only summaries)
        // ------------------------------------------------------------------
        /// <summary>Visit history of a patient of the current clinic.</summary>
        public static Task<ServiceResult<List<Appointment>>> GetVisitHistoryAsync(int patientId)
        {
            return LoadProfileListAsync(
                Permission.AppointmentsView,
                "msg.noPermission",
                "the visit history",
                (clinicId) => PatientDAL.GetVisitHistoryAsync(clinicId, patientId));
        }

        /// <summary>
        /// Prescription history — only for roles allowed to see prescriptions
        /// (a Receptionist gets patients.prescriptionsHidden).
        /// </summary>
        public static Task<ServiceResult<List<Prescription>>> GetPrescriptionHistoryAsync(int patientId)
        {
            return LoadProfileListAsync(
                Permission.PrescriptionsView,
                "patients.prescriptionsHidden",
                "the prescription history",
                (clinicId) => PatientDAL.GetPrescriptionHistoryAsync(clinicId, patientId));
        }

        /// <summary>
        /// File metadata — only for roles allowed to see patient files.
        /// </summary>
        public static Task<ServiceResult<List<PatientFile>>> GetFilesAsync(int patientId)
        {
            return LoadProfileListAsync(
                Permission.PatientFilesView,
                "patients.filesHidden",
                "the patient files",
                (clinicId) => PatientDAL.GetFilesAsync(clinicId, patientId));
        }

        /// <summary>Invoice summaries of a patient (Billing allowed roles).</summary>
        public static Task<ServiceResult<List<Invoice>>> GetInvoicesAsync(int patientId)
        {
            return LoadProfileListAsync(
                Permission.BillingView,
                "msg.noPermission",
                "the patient invoices",
                (clinicId) => PatientDAL.GetInvoicesAsync(clinicId, patientId));
        }

        /// <summary>
        /// Shared implementation of the profile reads: permission check, clinic
        /// context, exception logging and the localized failure message.
        /// </summary>
        private static async Task<ServiceResult<List<T>>> LoadProfileListAsync<T>(
            Permission permission,
            string deniedKey,
            string description,
            Func<int, Task<List<T>>> loader)
        {
            if (!PermissionService.CurrentUserCan(permission))
                return ServiceResult<List<T>>.ErrorKey(deniedKey);

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<T>>.ErrorKey("patients.noClinic");

            try
            {
                List<T> items = await loader(clinicId).ConfigureAwait(false);
                return ServiceResult<List<T>>.FromData(items);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load " + description + ".", ex);
                return ServiceResult<List<T>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation / helpers
        // ------------------------------------------------------------------
        /// <summary>
        /// Validates the patient fields (localized messages).
        /// Used by the dialog before saving and again by Create / Update.
        /// </summary>
        public static ServiceResult Validate(Patient patient)
        {
            if (patient == null) return ServiceResult.FailKey("msg.invalidInput");

            string fullName = (patient.FullName ?? string.Empty).Trim();
            if (fullName.Length == 0)
                return ServiceResult.FailKey("patients.validation.nameRequired");

            if (fullName.Length > MaxNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxNameLength));

            if (patient.DateOfBirth == default)
                return ServiceResult.FailKey("patients.validation.dobRequired");

            if (patient.DateOfBirth.Date > DateTime.Today)
                return ServiceResult.FailKey("validation.futureDate");

            int age = CalculateAge(patient.DateOfBirth);
            if (age > MaxAgeYears)
                return ServiceResult.Fail(L.T("patients.validation.dobTooOld", MaxAgeYears));

            if (string.IsNullOrWhiteSpace(patient.Gender) ||
                (!string.Equals(patient.Gender, "Male", StringComparison.OrdinalIgnoreCase) &&
                 !string.Equals(patient.Gender, "Female", StringComparison.OrdinalIgnoreCase)))
            {
                return ServiceResult.FailKey("patients.validation.genderRequired");
            }

            string phone = (patient.Phone ?? string.Empty).Trim();
            if (phone.Length > 0 && !EgyptianPhone.IsMatch(phone))
                return ServiceResult.FailKey("patients.validation.phoneInvalid");

            if (patient.Address != null && patient.Address.Trim().Length > MaxAddressLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxAddressLength));

            if (patient.HeightCm.HasValue &&
                (patient.HeightCm.Value < MinHeightCm || patient.HeightCm.Value > MaxHeightCm))
            {
                return ServiceResult.FailKey("patients.validation.heightRange");
            }

            if (patient.WeightKg.HasValue &&
                (patient.WeightKg.Value < MinWeightKg || patient.WeightKg.Value > MaxWeightKg))
            {
                return ServiceResult.FailKey("patients.validation.weightRange");
            }

            return ServiceResult.Ok();
        }

        /// <summary>True when the text is a valid Egyptian mobile number (01xxxxxxxxx).</summary>
        public static bool IsValidEgyptianPhone(string? phone)
        {
            if (string.IsNullOrWhiteSpace(phone)) return false;
            return EgyptianPhone.IsMatch(phone.Trim());
        }

        /// <summary>Full years between the date of birth and today.</summary>
        public static int CalculateAge(DateTime dateOfBirth)
        {
            DateTime today = DateTime.Today;
            if (dateOfBirth.Date > today) return 0;

            int age = today.Year - dateOfBirth.Year;
            if (dateOfBirth.Date > today.AddYears(-age)) age--;

            return age < 0 ? 0 : age;
        }

        /// <summary>BMI = weight / height² (null when a measurement is missing).</summary>
        public static decimal? CalculateBmi(decimal? heightCm, decimal? weightKg)
        {
            if (heightCm is null || weightKg is null) return null;
            if (heightCm.Value <= 0 || weightKg.Value <= 0) return null;

            decimal heightMeters = heightCm.Value / 100m;
            return Math.Round(weightKg.Value / (heightMeters * heightMeters), 1);
        }

        /// <summary>Clinic of the current session (null for a SuperAdmin).</summary>
        private static bool TryGetClinicId(out int clinicId)
        {
            clinicId = Session.ClinicID ?? 0;
            return clinicId > 0;
        }

        /// <summary>
        /// Trims the text fields, converts empty optional text to NULL and
        /// canonicalizes the gender / phone values.
        /// </summary>
        private static void Normalize(Patient patient)
        {
            patient.FullName = (patient.FullName ?? string.Empty).Trim();
            patient.Gender = string.Equals(patient.Gender, "Female", StringComparison.OrdinalIgnoreCase)
                ? "Female"
                : "Male";
            patient.DateOfBirth = patient.DateOfBirth.Date;

            patient.Phone = CleanOptional(patient.Phone);
            patient.Address = CleanOptional(patient.Address);
            patient.ChronicDiseases = CleanOptional(patient.ChronicDiseases);
            patient.Allergies = CleanOptional(patient.Allergies);
            patient.Notes = CleanOptional(patient.Notes);

            // Normalize the one-decimal measurements to the DECIMAL(5,1) scale.
            if (patient.HeightCm.HasValue)
                patient.HeightCm = Math.Round(patient.HeightCm.Value, 1);

            if (patient.WeightKg.HasValue)
                patient.WeightKg = Math.Round(patient.WeightKg.Value, 1);
        }

        private static string? CleanOptional(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim();
        }
    }
}
