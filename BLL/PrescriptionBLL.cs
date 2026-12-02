using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the prescription module.
    ///
    ///  - the clinic always comes from <see cref="Session.ClinicID"/> (never from
    ///    the UI), the doctor is the logged-in user,
    ///  - a prescription needs a patient of the clinic and at least one medicine,
    ///  - ALLERGY ALERT: the medicine name and its active ingredient are compared
    ///    with the patient's Allergies text. A match is a blocking warning in the UI
    ///    (<see cref="FindAllergyConflicts"/>) and is always written to AuditLog,
    ///    whether the doctor confirmed the item or ignored the warning,
    ///  - every save is written to AuditLog.
    /// </summary>
    public static class PrescriptionBLL
    {
        /// <summary>Rows per page of the prescriptions grid.</summary>
        public const int PageSize = 50;

        public const int MaxMedicineNameLength = 150;
        public const int MaxDoseLength = 50;
        public const int MaxFrequencyLength = 50;
        public const int MaxDurationLength = 50;
        public const int MaxInstructionsLength = 255;
        public const int MaxDiagnosisLength = 4000;
        public const int MaxNotesLength = 4000;

        /// <summary>Number of patients returned by the quick patient search.</summary>
        public const int PatientSearchTake = 20;

        /// <summary>Length of the history list shown for one patient.</summary>
        public const int HistoryTake = 200;

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>Loads one page of prescriptions of the clinic.</summary>
        public static async Task<ServiceResult<PagedResult<Prescription>>> GetPageAsync(
            int? patientId,
            DateTime? dateFrom,
            DateTime? dateTo,
            string? search,
            int pageNumber)
        {
            if (!PermissionService.CurrentUserCan(Permission.PrescriptionsView))
                return ServiceResult<PagedResult<Prescription>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PagedResult<Prescription>>.ErrorKey("prescriptions.noClinic");

            try
            {
                (DateTime? from, DateTime? to) = NormalizeRange(dateFrom, dateTo);

                PagedResult<Prescription> page = await PrescriptionDAL
                    .GetPageAsync(clinicId, patientId, from, to, search, pageNumber, PageSize)
                    .ConfigureAwait(false);

                return ServiceResult<PagedResult<Prescription>>.FromData(page);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the prescriptions page.", ex);
                return ServiceResult<PagedResult<Prescription>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one prescription with its medicine lines.</summary>
        public static async Task<ServiceResult<Prescription>> GetByIdAsync(int prescriptionId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PrescriptionsView))
                return ServiceResult<Prescription>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Prescription>.ErrorKey("prescriptions.noClinic");

            try
            {
                Prescription? prescription = await PrescriptionDAL
                    .GetByIdAsync(clinicId, prescriptionId)
                    .ConfigureAwait(false);

                return prescription == null
                    ? ServiceResult<Prescription>.ErrorKey("msg.notFound")
                    : ServiceResult<Prescription>.FromData(prescription);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load prescription " + prescriptionId + ".", ex);
                return ServiceResult<Prescription>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Prescription history of one patient (newest first).</summary>
        public static async Task<ServiceResult<List<Prescription>>> GetHistoryAsync(int patientId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PrescriptionsView))
                return ServiceResult<List<Prescription>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<Prescription>>.ErrorKey("prescriptions.noClinic");

            if (patientId <= 0)
                return ServiceResult<List<Prescription>>.ErrorKey("prescriptions.selectPatient");

            try
            {
                List<Prescription> history = await PrescriptionDAL
                    .GetHistoryAsync(clinicId, patientId, HistoryTake)
                    .ConfigureAwait(false);

                return ServiceResult<List<Prescription>>.FromData(history);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the prescription history of patient " + patientId + ".", ex);
                return ServiceResult<List<Prescription>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Quick patient picker (name / phone), first 20 matches of the clinic.</summary>
        public static async Task<ServiceResult<List<Patient>>> SearchPatientsAsync(string? search)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientsView))
                return ServiceResult<List<Patient>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<Patient>>.ErrorKey("prescriptions.noClinic");

            try
            {
                PagedResult<Patient> page = await PatientDAL
                    .GetPageAsync(clinicId, search, 1, PatientSearchTake)
                    .ConfigureAwait(false);

                return ServiceResult<List<Patient>>.FromData(page.Items);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not search the patients for the prescription.", ex);
                return ServiceResult<List<Patient>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Clinic of the current session (header of the printed prescription).</summary>
        public static async Task<ServiceResult<Clinic>> GetClinicAsync()
        {
            if (!PermissionService.CurrentUserCan(Permission.PrescriptionsView))
                return ServiceResult<Clinic>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Clinic>.ErrorKey("prescriptions.noClinic");

            try
            {
                Clinic? clinic = await ClinicDAL.GetByIdAsync(clinicId).ConfigureAwait(false);

                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the clinic of the session for the prescription header.", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Save
        // ------------------------------------------------------------------
        /// <summary>
        /// Saves a prescription with all of its medicine lines.
        /// The doctor is always the logged-in user and the clinic comes from the
        /// session; the UI values are therefore never trusted.
        /// </summary>
        public static async Task<ServiceResult<Prescription>> CreateAsync(Prescription prescription)
        {
            if (prescription == null) throw new ArgumentNullException(nameof(prescription));

            if (!PermissionService.CurrentUserCan(Permission.PrescriptionsManage))
                return ServiceResult<Prescription>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<Prescription>.ErrorKey("prescriptions.noClinic");

            ServiceResult validation = Validate(prescription);
            if (!validation.Success)
                return ServiceResult<Prescription>.Error(validation.Message);

            User? currentUser = Session.CurrentUser;
            if (currentUser == null || currentUser.UserID <= 0)
                return ServiceResult<Prescription>.ErrorKey("msg.noPermission");

            try
            {
                // The patient must exist in the clinic and must not be soft-deleted.
                Patient? patient = await PatientDAL
                    .GetByIdAsync(clinicId, prescription.PatientID)
                    .ConfigureAwait(false);

                if (patient == null)
                    return ServiceResult<Prescription>.ErrorKey("prescriptions.validation.patientRequired");

                prescription.ClinicID = clinicId;
                prescription.DoctorID = currentUser.UserID;

                // Every line is normalized; the allergy status is audited (a match
                // that was confirmed, or a match the doctor overrode / ignored).
                var confirmedWarnings = new List<string>();
                var openWarnings = new List<string>();

                foreach (PrescriptionItem item in prescription.Items)
                {
                    item.MedicineName = item.MedicineName.Trim();
                    item.Dose = TrimOrNull(item.Dose);
                    item.Frequency = TrimOrNull(item.Frequency);
                    item.Duration = TrimOrNull(item.Duration);
                    item.Instructions = TrimOrNull(item.Instructions);

                    List<string> matches = FindAllergyConflicts(
                        patient.Allergies,
                        item.MedicineName,
                        await ResolveIngredientAsync(item.MedicineName).ConfigureAwait(false));

                    if (matches.Count == 0) continue;

                    item.AllergyMatches = matches;

                    string text = item.MedicineName + " (allergy: " + string.Join(", ", matches) + ")";
                    if (item.AllergyConfirmed)
                        confirmedWarnings.Add(text);
                    else
                        openWarnings.Add(text);
                }

                int newId = await PrescriptionDAL.InsertAsync(prescription).ConfigureAwait(false);
                if (newId <= 0)
                    return ServiceResult<Prescription>.ErrorKey("msg.operationFailed");

                if (confirmedWarnings.Count > 0)
                {
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionPrescriptionAllergyOverride,
                        "Prescription " + newId + " for '" + patient.FullName +
                        "' contains medicines that match the patient's allergies and were " +
                        "confirmed by the doctor: " + string.Join("; ", confirmedWarnings) + ".",
                        tableName: "Prescriptions",
                        recordId: newId,
                        clinicId: clinicId).ConfigureAwait(false);
                }

                if (openWarnings.Count > 0)
                {
                    await AuditBLL.LogAsync(
                        AuditBLL.ActionPrescriptionAllergyWarning,
                        "Prescription " + newId + " for '" + patient.FullName +
                        "' contains medicines that match the patient's allergies: " +
                        string.Join("; ", openWarnings) + ".",
                        tableName: "Prescriptions",
                        recordId: newId,
                        clinicId: clinicId).ConfigureAwait(false);
                }

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPrescriptionCreated,
                    "Prescription " + newId + " for '" + patient.FullName + "': " +
                    prescription.Items.Count + " medicine(s). Diagnosis: " +
                    (string.IsNullOrWhiteSpace(prescription.Diagnosis) ? "-" : prescription.Diagnosis),
                    tableName: "Prescriptions",
                    recordId: newId,
                    clinicId: clinicId).ConfigureAwait(false);

                Prescription? saved = await PrescriptionDAL
                    .GetByIdAsync(clinicId, newId)
                    .ConfigureAwait(false);

                if (saved == null)
                    return ServiceResult<Prescription>.ErrorKey("msg.operationFailed");

                return ServiceResult<Prescription>.FromData(saved, L.T("prescriptions.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the prescription.", ex);
                return ServiceResult<Prescription>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Writes the "doctor confirmed the allergy warning" audit entry for one
        /// medicine added in the item dialog. Never throws.
        /// </summary>
        public static async Task LogAllergyOverrideAsync(
            Patient? patient,
            string? medicineName,
            IReadOnlyList<string>? matches)
        {
            try
            {
                string allergenText = matches == null || matches.Count == 0
                    ? "-"
                    : string.Join(", ", matches);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPrescriptionAllergyOverride,
                    "Allergy warning confirmed by the doctor for '" + (patient?.FullName ?? "-") +
                    "' (patient " + (patient?.PatientID.ToString(CultureInfo.InvariantCulture) ?? "-") +
                    "): medicine '" + (medicineName ?? "-") + "' matches allergy: " + allergenText + ".",
                    tableName: "Patients",
                    recordId: patient?.PatientID,
                    clinicId: Session.ClinicID).ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not write the allergy audit entry: " + ex.Message);
            }
        }

        // ------------------------------------------------------------------
        //  Validation / rules
        // ------------------------------------------------------------------
        /// <summary>Validates the prescription and its medicine lines.</summary>
        public static ServiceResult Validate(Prescription prescription)
        {
            if (prescription == null) return ServiceResult.FailKey("msg.invalidInput");

            if (prescription.PatientID <= 0)
                return ServiceResult.FailKey("prescriptions.validation.patientRequired");

            if (!string.IsNullOrWhiteSpace(prescription.Diagnosis) &&
                prescription.Diagnosis.Trim().Length > MaxDiagnosisLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxDiagnosisLength));

            if (!string.IsNullOrWhiteSpace(prescription.Notes) &&
                prescription.Notes.Trim().Length > MaxNotesLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxNotesLength));

            if (prescription.Items == null || prescription.Items.Count == 0)
                return ServiceResult.FailKey("prescriptions.validation.itemRequired");

            foreach (PrescriptionItem item in prescription.Items)
            {
                if (item == null || string.IsNullOrWhiteSpace(item.MedicineName))
                    return ServiceResult.FailKey("prescriptions.validation.medicineRequired");

                if (item.MedicineName.Trim().Length > MaxMedicineNameLength)
                    return ServiceResult.Fail(L.T("validation.maxLength", MaxMedicineNameLength));

                if (!string.IsNullOrWhiteSpace(item.Dose) && item.Dose.Trim().Length > MaxDoseLength)
                    return ServiceResult.Fail(L.T("validation.maxLength", MaxDoseLength));

                if (!string.IsNullOrWhiteSpace(item.Frequency) && item.Frequency.Trim().Length > MaxFrequencyLength)
                    return ServiceResult.Fail(L.T("validation.maxLength", MaxFrequencyLength));

                if (!string.IsNullOrWhiteSpace(item.Duration) && item.Duration.Trim().Length > MaxDurationLength)
                    return ServiceResult.Fail(L.T("validation.maxLength", MaxDurationLength));

                if (!string.IsNullOrWhiteSpace(item.Instructions) &&
                    item.Instructions.Trim().Length > MaxInstructionsLength)
                    return ServiceResult.Fail(L.T("validation.maxLength", MaxInstructionsLength));
            }

            return ServiceResult.Ok();
        }

        // ------------------------------------------------------------------
        //  Allergy matching
        // ------------------------------------------------------------------
        /// <summary>
        /// Compares the patient's allergy text with a medicine name and its active
        /// ingredient. Returns the allergen terms that matched (empty = safe).
        ///
        /// The comparison is deliberately conservative: the allergy text is split
        /// on the usual separators, then every term of at least 3 characters is
        /// searched inside the normalized medicine name / ingredient (both ways),
        /// so "Penicillin" also matches "Penicillin G" and "amoxicillin" matches
        /// "Amoxicillin / Clavulanic acid".
        /// </summary>
        public static List<string> FindAllergyConflicts(
            string? allergies,
            string? medicineName,
            string? activeIngredient)
        {
            var matches = new List<string>();

            if (string.IsNullOrWhiteSpace(allergies)) return matches;

            string name = Normalize(medicineName);
            string ingredient = Normalize(activeIngredient);
            string haystack = " " + name + " | " + ingredient + " ";

            foreach (string term in SplitAllergens(allergies))
            {
                string allergen = Normalize(term);
                if (allergen.Length < 3) continue;

                bool found = haystack.Contains(allergen, StringComparison.Ordinal);

                // The other direction: the medicine name / ingredient is a part of
                // the allergen (e.g. allergy "penicillin injection", medicine "penicillin").
                if (!found && name.Length >= 3 && allergen.Contains(name, StringComparison.Ordinal))
                    found = true;

                if (!found && ingredient.Length >= 3 && allergen.Contains(ingredient, StringComparison.Ordinal))
                    found = true;

                if (!found) continue;

                if (!matches.Exists(existing =>
                    string.Equals(existing, term.Trim(), StringComparison.OrdinalIgnoreCase)))
                {
                    matches.Add(term.Trim());
                }
            }

            return matches;
        }

        /// <summary>
        /// Async allergy check used by the item dialog: resolves the active
        /// ingredient of the catalogue when the caller does not know it, then
        /// delegates to <see cref="FindAllergyConflicts"/>.
        /// </summary>
        public static async Task<List<string>> CheckAllergyAsync(
            Patient? patient,
            string? medicineName,
            string? activeIngredient = null)
        {
            if (patient == null || !patient.HasAllergies || string.IsNullOrWhiteSpace(medicineName))
                return new List<string>();

            string? ingredient = activeIngredient;

            if (string.IsNullOrWhiteSpace(ingredient))
            {
                try
                {
                    Medicine? medicine = await MedicineDAL
                        .FindByNameAsync(medicineName)
                        .ConfigureAwait(false);

                    ingredient = medicine?.ActiveIngredient;
                }
                catch (Exception ex)
                {
                    // The allergy check must not fail because the catalogue lookup
                    // failed; the name itself is still compared.
                    Logger.Warn("Could not resolve the active ingredient of '" + medicineName +
                                "' for the allergy check: " + ex.Message);
                }
            }

            return FindAllergyConflicts(patient.Allergies, medicineName, ingredient);
        }

        /// <summary>Splits the free allergy text of the patient on the usual separators.</summary>
        private static IEnumerable<string> SplitAllergens(string allergies)
        {
            string[] parts = allergies.Split(
                new[] { ',', ';', '/', '|', '\r', '\n', '،', '؛', '+', '&' },
                StringSplitOptions.RemoveEmptyEntries);

            foreach (string part in parts)
            {
                string value = part.Trim();
                if (value.Length > 0)
                    yield return value;
            }
        }

        /// <summary>
        /// Normalizes a text for the allergy comparison: lower case, without
        /// Arabic diacritics / tatweel and with collapsed whitespace. Punctuation
        /// is removed so "Penicillin." still matches.
        /// </summary>
        public static string Normalize(string? text)
        {
            if (string.IsNullOrWhiteSpace(text)) return string.Empty;

            var builder = new StringBuilder(text.Length);

            foreach (char character in text.Normalize(NormalizationForm.FormC))
            {
                if (character == '\u0640') continue;                    // Arabic tatweel
                if (character >= '\u064B' && character <= '\u065F') continue; // Arabic diacritics

                if (char.IsLetterOrDigit(character) || character == ' ')
                    builder.Append(char.ToLowerInvariant(character));
                else
                    builder.Append(' ');
            }

            string collapsed = builder.ToString();

            while (collapsed.Contains("  ", StringComparison.Ordinal))
                collapsed = collapsed.Replace("  ", " ", StringComparison.Ordinal);

            return collapsed.Trim();
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>Clinic of the current session (false for a SuperAdmin).</summary>
        private static bool TryGetClinicId(out int clinicId)
        {
            clinicId = Session.ClinicID ?? 0;
            return clinicId > 0;
        }

        /// <summary>Active ingredient of a medicine name (null when unknown / free text).</summary>
        private static async Task<string?> ResolveIngredientAsync(string? medicineName)
        {
            if (string.IsNullOrWhiteSpace(medicineName)) return null;

            try
            {
                Medicine? medicine = await MedicineDAL.FindByNameAsync(medicineName).ConfigureAwait(false);
                return medicine?.ActiveIngredient;
            }
            catch (Exception ex)
            {
                Logger.Warn("Could not resolve the active ingredient of '" + medicineName + "': " + ex.Message);
                return null;
            }
        }

        /// <summary>Trims an optional text and returns null when it is empty.</summary>
        private static string? TrimOrNull(string? value)
        {
            return string.IsNullOrWhiteSpace(value) ? null : value.Trim();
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
