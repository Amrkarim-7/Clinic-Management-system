using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using ClinicManagement.DAL;
using ClinicManagement.Helpers;
using ClinicManagement.Models;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Business rules of the Stage 5 (part A) clinic settings.
    ///
    /// The screen is split into independent sections, and every section has its
    /// own load / save pair so a form can save one tab without touching the
    /// others:
    ///  - general information (name, addresses, phone, binary logo),
    ///  - location / Google data (map URL, coordinates, place id, rating),
    ///  - prices and appointment slot length,
    ///  - doctor public profile (bio, specialty, experience, binary photo),
    ///  - working schedule (up to two shifts per day),
    ///  - public media gallery (maximum <see cref="MaxMediaImages"/> images).
    ///
    /// Rules:
    ///  - <see cref="Permission.SettingsManage"/> is required for every read and
    ///    every write (Doctor + SuperAdmin). A Receptionist is refused.
    ///  - a Doctor always edits the clinic of <see cref="Session.ClinicID"/>; the
    ///    id passed by the UI is ignored, so a clinic can never edit another one.
    ///  - a SuperAdmin has no clinic and must pass the target clinic id of the
    ///    clinic he manages (the UI picks it). This keeps the future
    ///    "manage any clinic" screen compatible with the same service.
    ///  - every write is validated here, then written through
    ///    <see cref="ClinicSettingsDAL"/> and recorded in the audit log. Binary
    ///    image bytes are never written to the audit log.
    ///  - the public profile read (<see cref="GetPublicProfileAsync"/>) contains
    ///    only public data and is ready for the future booking API. No API and no
    ///    website is built in this stage.
    /// </summary>
    public static class ClinicSettingsBLL
    {
        // ------------------------------------------------------------------
        //  Limits (mirror the database columns)
        // ------------------------------------------------------------------
        /// <summary>Maximum number of public gallery images per clinic.</summary>
        public const int MaxMediaImages = 4;

        /// <summary>Maximum size of one logo / doctor photo / gallery image (2 MB).</summary>
        public const long MaxImageSizeBytes = 2L * 1024L * 1024L;

        /// <summary>Maximum length of Clinics.AddressText.</summary>
        public const int MaxAddressTextLength = 500;

        /// <summary>Maximum length of Clinics.GoogleMapsUrl.</summary>
        public const int MaxMapsUrlLength = 500;

        /// <summary>Maximum length of Clinics.GooglePlaceId.</summary>
        public const int MaxPlaceIdLength = 200;

        /// <summary>Maximum length of Clinics.DoctorSpecialty.</summary>
        public const int MaxSpecialtyLength = 200;

        /// <summary>
        /// Maximum length of the free doctor bio / experience text. The columns are
        /// NVARCHAR(MAX); this is a reasonable UI limit (recorded in PROGRESS.md).
        /// </summary>
        public const int MaxProfileTextLength = 4000;

        /// <summary>Maximum length of ClinicMedia.FileName.</summary>
        public const int MaxMediaFileNameLength = 255;

        /// <summary>Minimum appointment slot length in minutes.</summary>
        public const int MinSlotMinutes = 5;

        /// <summary>Maximum appointment slot length in minutes.</summary>
        public const int MaxSlotMinutes = 120;

        /// <summary>Default appointment slot length in minutes.</summary>
        public const int DefaultSlotMinutes = 15;

        /// <summary>Largest value accepted by DECIMAL(10,2) price columns.</summary>
        public const decimal MaxPrice = 99999999.99m;

        /// <summary>Shortest accepted shift (5 minutes).</summary>
        public static readonly TimeSpan MinShiftDuration = TimeSpan.FromMinutes(5);

        /// <summary>Opening time used when a clinic has no shift rows (legacy default).</summary>
        public static readonly TimeSpan DefaultOpenTime = new TimeSpan(8, 0, 0);

        /// <summary>Closing time used when a clinic has no shift rows (legacy default).</summary>
        public static readonly TimeSpan DefaultCloseTime = new TimeSpan(21, 45, 0);

        public const string JpegContentType = "image/jpeg";
        public const string PngContentType = "image/png";

        // ------------------------------------------------------------------
        //  General information
        // ------------------------------------------------------------------
        /// <summary>Loads the general information of the target clinic.</summary>
        public static async Task<ServiceResult<Clinic>> GetGeneralAsync(int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            try
            {
                Clinic? clinic = await ClinicSettingsDAL.GetGeneralAsync(clinicId).ConfigureAwait(false);
                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the general settings of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Saves the general information (name, addresses, phone).</summary>
        public static async Task<ServiceResult<Clinic>> SaveGeneralAsync(
            Clinic clinic,
            int? targetClinicId = null)
        {
            if (clinic == null) throw new ArgumentNullException(nameof(clinic));

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            clinic.ClinicID = clinicId;

            ServiceResult validation = ValidateGeneral(clinic);
            if (!validation.Success)
                return ServiceResult<Clinic>.Error(validation.Message);

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                clinic.ClinicName = clinic.ClinicName.Trim();
                clinic.Address = Normalize(clinic.Address);
                clinic.AddressText = Normalize(clinic.AddressText);
                clinic.Phone = Normalize(clinic.Phone);

                // The name stays unique across the installation.
                if (await ClinicDAL.NameExistsAsync(clinic.ClinicName, clinic.ClinicID).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("clinics.validation.nameExists");

                int affected = await ClinicSettingsDAL.UpdateGeneralAsync(clinic).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                await AuditSectionAsync(
                    clinicId,
                    "general information",
                    "Name='" + clinic.ClinicName + "', phone='" + (clinic.Phone ?? string.Empty) +
                    "', address='" + (clinic.Address ?? string.Empty) + "'.").ConfigureAwait(false);

                Clinic? saved = await ClinicSettingsDAL.GetGeneralAsync(clinicId).ConfigureAwait(false);
                return saved == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(saved, L.T("clinicsettings.generalSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the general settings of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Location / Google data
        // ------------------------------------------------------------------
        /// <summary>Loads the location / Google settings of the target clinic.</summary>
        public static async Task<ServiceResult<Clinic>> GetLocationAsync(int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            try
            {
                Clinic? clinic = await ClinicSettingsDAL.GetLocationAsync(clinicId).ConfigureAwait(false);
                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the location settings of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Saves the location / Google settings.</summary>
        public static async Task<ServiceResult<Clinic>> SaveLocationAsync(
            Clinic clinic,
            int? targetClinicId = null)
        {
            if (clinic == null) throw new ArgumentNullException(nameof(clinic));

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            clinic.ClinicID = clinicId;

            ServiceResult validation = ValidateLocation(clinic);
            if (!validation.Success)
                return ServiceResult<Clinic>.Error(validation.Message);

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                clinic.GoogleMapsUrl = Normalize(clinic.GoogleMapsUrl);
                clinic.GooglePlaceId = Normalize(clinic.GooglePlaceId);
                clinic.AddressText = Normalize(clinic.AddressText);

                int affected = await ClinicSettingsDAL.UpdateLocationAsync(clinic).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                await AuditSectionAsync(
                    clinicId,
                    "location",
                    "Map URL='" + (clinic.GoogleMapsUrl ?? string.Empty) +
                    "', latitude=" + FormatNullable(clinic.Latitude) +
                    ", longitude=" + FormatNullable(clinic.Longitude) +
                    ", place id='" + (clinic.GooglePlaceId ?? string.Empty) +
                    "', rating=" + FormatNullable(clinic.GoogleRating) +
                    ", review count=" + FormatNullable(clinic.GoogleReviewCount) + ".").ConfigureAwait(false);

                Clinic? saved = await ClinicSettingsDAL.GetLocationAsync(clinicId).ConfigureAwait(false);
                return saved == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(saved, L.T("clinicsettings.locationSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the location settings of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Prices / slot length
        // ------------------------------------------------------------------
        /// <summary>Loads the price / slot settings of the target clinic.</summary>
        public static async Task<ServiceResult<Clinic>> GetPricesAsync(int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            try
            {
                Clinic? clinic = await ClinicSettingsDAL.GetPricesAsync(clinicId).ConfigureAwait(false);
                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the price settings of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Saves the prices and the appointment slot length.</summary>
        public static async Task<ServiceResult<Clinic>> SavePricesAsync(
            Clinic clinic,
            int? targetClinicId = null)
        {
            if (clinic == null) throw new ArgumentNullException(nameof(clinic));

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            clinic.ClinicID = clinicId;

            ServiceResult validation = ValidatePrices(clinic);
            if (!validation.Success)
                return ServiceResult<Clinic>.Error(validation.Message);

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                int affected = await ClinicSettingsDAL.UpdatePricesAsync(clinic).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                await AuditSectionAsync(
                    clinicId,
                    "prices",
                    "Exam price=" + FormatNullable(clinic.ExamPrice) +
                    ", follow-up price=" + FormatNullable(clinic.FollowUpPrice) +
                    ", slot minutes=" + clinic.SlotMinutes + ".").ConfigureAwait(false);

                Clinic? saved = await ClinicSettingsDAL.GetPricesAsync(clinicId).ConfigureAwait(false);
                return saved == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(saved, L.T("clinicsettings.pricesSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the price settings of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Doctor public profile
        // ------------------------------------------------------------------
        /// <summary>Loads the doctor profile text (the photo is loaded separately).</summary>
        public static async Task<ServiceResult<Clinic>> GetDoctorProfileAsync(int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            try
            {
                Clinic? clinic = await ClinicSettingsDAL.GetDoctorProfileAsync(clinicId).ConfigureAwait(false);
                return clinic == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(clinic);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the doctor profile of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Saves the doctor profile text (the photo is saved separately).</summary>
        public static async Task<ServiceResult<Clinic>> SaveDoctorProfileAsync(
            Clinic clinic,
            int? targetClinicId = null)
        {
            if (clinic == null) throw new ArgumentNullException(nameof(clinic));

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<Clinic>.ErrorKey(errorKey);

            clinic.ClinicID = clinicId;

            ServiceResult validation = ValidateDoctorProfile(clinic);
            if (!validation.Success)
                return ServiceResult<Clinic>.Error(validation.Message);

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                clinic.DoctorBio = Normalize(clinic.DoctorBio);
                clinic.DoctorSpecialty = Normalize(clinic.DoctorSpecialty);
                clinic.DoctorExperience = Normalize(clinic.DoctorExperience);

                int affected = await ClinicSettingsDAL.UpdateDoctorProfileAsync(clinic).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult<Clinic>.ErrorKey("msg.notFound");

                await AuditSectionAsync(
                    clinicId,
                    "doctor profile",
                    "Specialty='" + (clinic.DoctorSpecialty ?? string.Empty) +
                    "', bio length=" + TextLength(clinic.DoctorBio) +
                    ", experience length=" + TextLength(clinic.DoctorExperience) + ".").ConfigureAwait(false);

                Clinic? saved = await ClinicSettingsDAL.GetDoctorProfileAsync(clinicId).ConfigureAwait(false);
                return saved == null
                    ? ServiceResult<Clinic>.ErrorKey("msg.notFound")
                    : ServiceResult<Clinic>.FromData(saved, L.T("clinicsettings.doctorSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the doctor profile of clinic " + clinicId + ".", ex);
                return ServiceResult<Clinic>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Binary logo / doctor photo
        // ------------------------------------------------------------------
        /// <summary>Loads the binary logo (empty when the clinic has no logo).</summary>
        public static async Task<ServiceResult<ClinicImage>> GetLogoAsync(int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<ClinicImage>.ErrorKey(errorKey);

            try
            {
                ClinicImage? image = await ClinicSettingsDAL.GetLogoAsync(clinicId).ConfigureAwait(false);
                return image == null
                    ? ServiceResult<ClinicImage>.ErrorKey("msg.notFound")
                    : ServiceResult<ClinicImage>.FromData(image);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the logo of clinic " + clinicId + ".", ex);
                return ServiceResult<ClinicImage>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Stores (or clears, when <paramref name="data"/> is null / empty) the logo.
        /// Only JPG / PNG up to 2 MB are accepted; the content type is derived from
        /// the magic bytes, never from the file extension.
        /// </summary>
        public static Task<ServiceResult> SaveLogoAsync(
            byte[]? data,
            string? declaredContentType = null,
            int? targetClinicId = null)
        {
            return SaveBinaryImageAsync(data, declaredContentType, targetClinicId, isLogo: true);
        }

        /// <summary>Removes the stored logo.</summary>
        public static Task<ServiceResult> ClearLogoAsync(int? targetClinicId = null)
        {
            return SaveBinaryImageAsync(null, null, targetClinicId, isLogo: true);
        }

        /// <summary>Loads the binary doctor photo (empty when there is no photo).</summary>
        public static async Task<ServiceResult<ClinicImage>> GetDoctorPhotoAsync(int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<ClinicImage>.ErrorKey(errorKey);

            try
            {
                ClinicImage? image = await ClinicSettingsDAL.GetDoctorPhotoAsync(clinicId).ConfigureAwait(false);
                return image == null
                    ? ServiceResult<ClinicImage>.ErrorKey("msg.notFound")
                    : ServiceResult<ClinicImage>.FromData(image);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the doctor photo of clinic " + clinicId + ".", ex);
                return ServiceResult<ClinicImage>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Stores (or clears) the doctor photo; same rules as the logo.</summary>
        public static Task<ServiceResult> SaveDoctorPhotoAsync(
            byte[]? data,
            string? declaredContentType = null,
            int? targetClinicId = null)
        {
            return SaveBinaryImageAsync(data, declaredContentType, targetClinicId, isLogo: false);
        }

        /// <summary>Removes the stored doctor photo.</summary>
        public static Task<ServiceResult> ClearDoctorPhotoAsync(int? targetClinicId = null)
        {
            return SaveBinaryImageAsync(null, null, targetClinicId, isLogo: false);
        }

        /// <summary>Shared implementation of the logo / doctor photo save.</summary>
        private static async Task<ServiceResult> SaveBinaryImageAsync(
            byte[]? data,
            string? declaredContentType,
            int? targetClinicId,
            bool isLogo)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult.FailKey(errorKey);

            bool clearing = data == null || data.Length == 0;
            string? detected = null;

            if (!clearing)
            {
                ServiceResult validation = ValidateImage(data, declaredContentType, out detected);
                if (!validation.Success)
                    return validation;
            }

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult.FailKey("msg.notFound");

                int affected = isLogo
                    ? await ClinicSettingsDAL.UpdateLogoAsync(clinicId, data, detected).ConfigureAwait(false)
                    : await ClinicSettingsDAL.UpdateDoctorPhotoAsync(clinicId, data, detected).ConfigureAwait(false);

                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                string section = isLogo ? "logo" : "doctor photo";
                string action = clearing
                    ? section + " cleared."
                    : section + " updated: content type='" + detected + "', size=" + data!.Length + " bytes.";

                // Never pass the image bytes to the audit log.
                await AuditSectionAsync(clinicId, section, action).ConfigureAwait(false);

                string messageKey = isLogo
                    ? (clearing ? "clinicsettings.logoCleared" : "clinicsettings.logoSaved")
                    : (clearing ? "clinicsettings.doctorPhotoCleared" : "clinicsettings.doctorPhotoSaved");

                return ServiceResult.Ok(L.T(messageKey));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the " + (isLogo ? "logo" : "doctor photo") +
                             " of clinic " + clinicId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Working schedule
        // ------------------------------------------------------------------
        /// <summary>
        /// Loads the stored shifts ordered by day and shift. An empty list means
        /// "not configured"; the clinic then uses <see cref="DefaultOpenTime"/> -
        /// <see cref="DefaultCloseTime"/> on every day.
        /// </summary>
        public static async Task<ServiceResult<List<ClinicScheduleShift>>> GetScheduleAsync(
            int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey(errorKey);

            try
            {
                List<ClinicScheduleShift> shifts = await ClinicSettingsDAL
                    .GetScheduleAsync(clinicId)
                    .ConfigureAwait(false);

                return ServiceResult<List<ClinicScheduleShift>>.FromData(shifts);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the schedule of clinic " + clinicId + ".", ex);
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Returns the effective schedule: the stored shifts, or the legacy default
        /// (every day 08:00 - 21:45) when the clinic has no row. Intended for the
        /// future booking API; it does not require a screen permission.
        /// </summary>
        public static async Task<ServiceResult<List<ClinicScheduleShift>>> GetEffectiveScheduleAsync(int clinicId)
        {
            if (clinicId <= 0)
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.invalidInput");

            try
            {
                List<ClinicScheduleShift> shifts = await ClinicSettingsDAL
                    .GetScheduleAsync(clinicId)
                    .ConfigureAwait(false);

                if (shifts.Count == 0)
                    shifts = CreateDefaultSchedule(clinicId);

                return ServiceResult<List<ClinicScheduleShift>>.FromData(shifts);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the effective schedule of clinic " + clinicId + ".", ex);
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Replaces the whole schedule of the target clinic in one transaction.
        /// An empty list is valid and means "use the legacy default".
        /// </summary>
        public static async Task<ServiceResult<List<ClinicScheduleShift>>> SaveScheduleAsync(
            IReadOnlyList<ClinicScheduleShift>? shifts,
            int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey(errorKey);

            ServiceResult validation = ValidateSchedule(shifts);
            if (!validation.Success)
                return ServiceResult<List<ClinicScheduleShift>>.Error(validation.Message);

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.notFound");

                // Work on copies so the caller's objects keep their original ids.
                var rows = new List<ClinicScheduleShift>(shifts!.Count);
                foreach (ClinicScheduleShift shift in shifts)
                {
                    ClinicScheduleShift copy = shift.Clone();
                    copy.ShiftID = 0;
                    copy.ClinicID = clinicId;
                    rows.Add(copy);
                }

                int inserted = await ClinicSettingsDAL
                    .ReplaceScheduleAsync(clinicId, rows)
                    .ConfigureAwait(false);

                await AuditSectionAsync(
                    clinicId,
                    "schedule",
                    "Schedule replaced: " + inserted + " shift row(s)." +
                    (inserted == 0 ? " The clinic uses the legacy default 08:00-21:45." : string.Empty))
                    .ConfigureAwait(false);

                List<ClinicScheduleShift> saved = await ClinicSettingsDAL
                    .GetScheduleAsync(clinicId)
                    .ConfigureAwait(false);

                return ServiceResult<List<ClinicScheduleShift>>.FromData(
                    saved,
                    L.T("clinicsettings.scheduleSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not save the schedule of clinic " + clinicId + ".", ex);
                return ServiceResult<List<ClinicScheduleShift>>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Builds the legacy default schedule (every day, shift 1,
        /// <see cref="DefaultOpenTime"/> - <see cref="DefaultCloseTime"/>).
        /// </summary>
        public static List<ClinicScheduleShift> CreateDefaultSchedule(int clinicId = 0)
        {
            var shifts = new List<ClinicScheduleShift>(7);

            for (int day = 0; day <= 6; day++)
            {
                shifts.Add(new ClinicScheduleShift
                {
                    ClinicID = clinicId,
                    DayOfWeek = day,
                    ShiftNumber = ClinicScheduleShift.FirstShift,
                    OpenTime = DefaultOpenTime,
                    CloseTime = DefaultCloseTime
                });
            }

            return shifts;
        }

        // ------------------------------------------------------------------
        //  Public media gallery
        // ------------------------------------------------------------------
        /// <summary>Loads the gallery metadata (no image bytes).</summary>
        public static async Task<ServiceResult<List<ClinicMedia>>> GetMediaListAsync(
            int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<List<ClinicMedia>>.ErrorKey(errorKey);

            try
            {
                List<ClinicMedia> media = await ClinicSettingsDAL
                    .GetMediaListAsync(clinicId)
                    .ConfigureAwait(false);

                return ServiceResult<List<ClinicMedia>>.FromData(media);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the media gallery of clinic " + clinicId + ".", ex);
                return ServiceResult<List<ClinicMedia>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Loads one gallery image WITH its bytes (clinic scoped).</summary>
        public static async Task<ServiceResult<ClinicMedia>> GetMediaFileAsync(
            int mediaId,
            int? targetClinicId = null)
        {
            if (mediaId <= 0)
                return ServiceResult<ClinicMedia>.ErrorKey("msg.invalidInput");

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<ClinicMedia>.ErrorKey(errorKey);

            try
            {
                ClinicMedia? media = await ClinicSettingsDAL
                    .GetMediaFileAsync(clinicId, mediaId)
                    .ConfigureAwait(false);

                return media == null
                    ? ServiceResult<ClinicMedia>.ErrorKey("msg.notFound")
                    : ServiceResult<ClinicMedia>.FromData(media);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load media " + mediaId + " of clinic " + clinicId + ".", ex);
                return ServiceResult<ClinicMedia>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>
        /// Adds one image to the gallery. The limit of
        /// <see cref="MaxMediaImages"/> images is checked here; when
        /// <paramref name="sortOrder"/> is null the lowest free order is used.
        /// </summary>
        public static async Task<ServiceResult<ClinicMedia>> AddMediaAsync(
            string? fileName,
            byte[]? data,
            int? sortOrder = null,
            int? targetClinicId = null)
        {
            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<ClinicMedia>.ErrorKey(errorKey);

            if (!TryNormalizeMediaFileName(fileName, out string safeFileName))
                return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.invalidMediaFileName");

            ServiceResult imageValidation = ValidateImage(data, null, out string? detected);
            if (!imageValidation.Success)
                return ServiceResult<ClinicMedia>.Error(imageValidation.Message);

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<ClinicMedia>.ErrorKey("msg.notFound");

                int count = await ClinicSettingsDAL.CountMediaAsync(clinicId).ConfigureAwait(false);
                if (count >= MaxMediaImages)
                    return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.mediaLimit");

                List<ClinicMedia> existing = await ClinicSettingsDAL
                    .GetMediaListAsync(clinicId)
                    .ConfigureAwait(false);

                int order;
                if (sortOrder.HasValue)
                {
                    order = sortOrder.Value;
                    if (order < 1 || order > MaxMediaImages)
                        return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.mediaSortOrder");
                }
                else
                {
                    order = FirstFreeSortOrder(existing);
                    if (order == 0)
                        return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.mediaLimit");
                }

                if (await ClinicSettingsDAL.MediaSortOrderExistsAsync(clinicId, order).ConfigureAwait(false))
                    return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.mediaSortOrderTaken");

                var media = new ClinicMedia
                {
                    ClinicID = clinicId,
                    SortOrder = order,
                    FileName = safeFileName,
                    ContentType = detected!,
                    FileData = data
                };

                int mediaId = await ClinicSettingsDAL.InsertMediaAsync(media).ConfigureAwait(false);
                if (mediaId <= 0)
                    return ServiceResult<ClinicMedia>.ErrorKey("msg.operationFailed");

                await AuditSectionAsync(
                    clinicId,
                    "media",
                    "Image #" + order + " added: '" + safeFileName +
                    "', content type='" + detected + "', size=" + data!.Length + " bytes.")
                    .ConfigureAwait(false);

                ClinicMedia? saved = await ClinicSettingsDAL
                    .GetMediaFileAsync(clinicId, mediaId)
                    .ConfigureAwait(false);

                return saved == null
                    ? ServiceResult<ClinicMedia>.ErrorKey("msg.notFound")
                    : ServiceResult<ClinicMedia>.FromData(saved, L.T("clinicsettings.mediaSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not add a media image to clinic " + clinicId + ".", ex);
                return ServiceResult<ClinicMedia>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Updates one gallery image. When <see cref="ClinicMedia.FileData"/> is null
        /// only the metadata (name / order / content type) changes; when bytes are
        /// supplied they are validated like a new image.
        /// </summary>
        public static async Task<ServiceResult<ClinicMedia>> UpdateMediaAsync(
            ClinicMedia media,
            int? targetClinicId = null)
        {
            if (media == null) throw new ArgumentNullException(nameof(media));

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult<ClinicMedia>.ErrorKey(errorKey);

            if (media.MediaID <= 0)
                return ServiceResult<ClinicMedia>.ErrorKey("msg.invalidInput");

            if (!TryNormalizeMediaFileName(media.FileName, out string safeFileName))
                return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.invalidMediaFileName");

            if (media.SortOrder < 1 || media.SortOrder > MaxMediaImages)
                return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.mediaSortOrder");

            string? detected = null;
            bool replacingBytes = media.FileData != null && media.FileData.Length > 0;

            if (replacingBytes)
            {
                ServiceResult imageValidation = ValidateImage(media.FileData, null, out detected);
                if (!imageValidation.Success)
                    return ServiceResult<ClinicMedia>.Error(imageValidation.Message);
            }
            else
            {
                string? existingType = NormalizeContentType(media.ContentType);
                if (existingType == null)
                    return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.invalidImage");
                detected = existingType;
            }

            try
            {
                if (Session.IsSuperAdmin &&
                    !await ClinicSettingsDAL.ClinicExistsAsync(clinicId).ConfigureAwait(false))
                    return ServiceResult<ClinicMedia>.ErrorKey("msg.notFound");

                if (await ClinicSettingsDAL
                        .MediaSortOrderExistsAsync(clinicId, media.SortOrder, media.MediaID)
                        .ConfigureAwait(false))
                    return ServiceResult<ClinicMedia>.ErrorKey("clinicsettings.mediaSortOrderTaken");

                media.ClinicID = clinicId;
                media.FileName = safeFileName;
                media.ContentType = detected!;

                int affected = await ClinicSettingsDAL.UpdateMediaAsync(media).ConfigureAwait(false);
                if (affected == 0)
                    return ServiceResult<ClinicMedia>.ErrorKey("msg.notFound");

                await AuditSectionAsync(
                    clinicId,
                    "media",
                    "Image #" + media.MediaID + " updated: '" + safeFileName +
                    "', order=" + media.SortOrder +
                    ", bytes replaced=" + replacingBytes + ".").ConfigureAwait(false);

                ClinicMedia? saved = await ClinicSettingsDAL
                    .GetMediaFileAsync(clinicId, media.MediaID)
                    .ConfigureAwait(false);

                return saved == null
                    ? ServiceResult<ClinicMedia>.ErrorKey("msg.notFound")
                    : ServiceResult<ClinicMedia>.FromData(saved, L.T("clinicsettings.mediaSaved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not update media " + media.MediaID + " of clinic " + clinicId + ".", ex);
                return ServiceResult<ClinicMedia>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>Deletes one gallery image of the target clinic.</summary>
        public static async Task<ServiceResult> DeleteMediaAsync(
            int mediaId,
            int? targetClinicId = null)
        {
            if (mediaId <= 0)
                return ServiceResult.FailKey("msg.invalidInput");

            if (!TryResolveClinicId(targetClinicId, out int clinicId, out string errorKey))
                return ServiceResult.FailKey(errorKey);

            try
            {
                int affected = await ClinicSettingsDAL
                    .DeleteMediaAsync(clinicId, mediaId)
                    .ConfigureAwait(false);

                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditSectionAsync(
                    clinicId,
                    "media",
                    "Image #" + mediaId + " deleted.").ConfigureAwait(false);

                return ServiceResult.Ok(L.T("clinicsettings.mediaDeleted"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not delete media " + mediaId + " of clinic " + clinicId + ".", ex);
                return ServiceResult.FailKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Public profile (future booking API)
        // ------------------------------------------------------------------
        /// <summary>
        /// Reads the public profile of one clinic. This is the read model of the
        /// future booking website, so it deliberately has NO screen permission and
        /// returns only public data (no patients, users, invoices or expenses).
        /// Binary images are represented by their content type / Has... flags.
        /// </summary>
        public static async Task<ServiceResult<ClinicPublicProfile>> GetPublicProfileAsync(int clinicId)
        {
            if (clinicId <= 0)
                return ServiceResult<ClinicPublicProfile>.ErrorKey("msg.invalidInput");

            try
            {
                ClinicPublicProfile? profile = await ClinicSettingsDAL
                    .GetPublicProfileAsync(clinicId)
                    .ConfigureAwait(false);

                return profile == null
                    ? ServiceResult<ClinicPublicProfile>.ErrorKey("msg.notFound")
                    : ServiceResult<ClinicPublicProfile>.FromData(profile);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the public profile of clinic " + clinicId + ".", ex);
                return ServiceResult<ClinicPublicProfile>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Validation
        // ------------------------------------------------------------------
        /// <summary>Validates the general information section.</summary>
        public static ServiceResult ValidateGeneral(Clinic? clinic)
        {
            if (clinic == null) return ServiceResult.FailKey("msg.invalidInput");

            string name = (clinic.ClinicName ?? string.Empty).Trim();
            if (name.Length == 0)
                return ServiceResult.FailKey("clinics.validation.nameRequired");

            if (name.Length > ClinicBLL.MaxNameLength)
                return ServiceResult.Fail(L.T("validation.maxLength", ClinicBLL.MaxNameLength));

            if (!string.IsNullOrWhiteSpace(clinic.Address) &&
                clinic.Address.Trim().Length > ClinicBLL.MaxAddressLength)
                return ServiceResult.Fail(L.T("validation.maxLength", ClinicBLL.MaxAddressLength));

            if (!string.IsNullOrWhiteSpace(clinic.AddressText) &&
                clinic.AddressText.Trim().Length > MaxAddressTextLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxAddressTextLength));

            if (!string.IsNullOrWhiteSpace(clinic.Phone) &&
                clinic.Phone.Trim().Length > ClinicBLL.MaxPhoneLength)
                return ServiceResult.Fail(L.T("validation.maxLength", ClinicBLL.MaxPhoneLength));

            return ServiceResult.Ok();
        }

        /// <summary>Validates the location / Google section.</summary>
        public static ServiceResult ValidateLocation(Clinic? clinic)
        {
            if (clinic == null) return ServiceResult.FailKey("msg.invalidInput");

            if (!string.IsNullOrWhiteSpace(clinic.AddressText) &&
                clinic.AddressText.Trim().Length > MaxAddressTextLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxAddressTextLength));

            string url = (clinic.GoogleMapsUrl ?? string.Empty).Trim();
            if (url.Length > 0)
            {
                if (url.Length > MaxMapsUrlLength)
                    return ServiceResult.Fail(L.T("validation.maxLength", MaxMapsUrlLength));

                if (!url.StartsWith("https://", StringComparison.OrdinalIgnoreCase))
                    return ServiceResult.FailKey("clinicsettings.urlHttpsRequired");
            }

            if (clinic.Latitude.HasValue &&
                (clinic.Latitude.Value < -90m || clinic.Latitude.Value > 90m))
                return ServiceResult.FailKey("clinicsettings.latitudeRange");

            if (clinic.Longitude.HasValue &&
                (clinic.Longitude.Value < -180m || clinic.Longitude.Value > 180m))
                return ServiceResult.FailKey("clinicsettings.longitudeRange");

            string placeId = (clinic.GooglePlaceId ?? string.Empty).Trim();
            if (placeId.Length > MaxPlaceIdLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxPlaceIdLength));

            if (clinic.GoogleRating.HasValue &&
                (clinic.GoogleRating.Value < 0m || clinic.GoogleRating.Value > 5m))
                return ServiceResult.FailKey("clinicsettings.ratingRange");

            if (clinic.GoogleReviewCount.HasValue && clinic.GoogleReviewCount.Value < 0)
                return ServiceResult.FailKey("clinicsettings.reviewCountRange");

            return ServiceResult.Ok();
        }

        /// <summary>Validates the prices / slot section.</summary>
        public static ServiceResult ValidatePrices(Clinic? clinic)
        {
            if (clinic == null) return ServiceResult.FailKey("msg.invalidInput");

            if (clinic.ExamPrice.HasValue &&
                (clinic.ExamPrice.Value < 0m || clinic.ExamPrice.Value > MaxPrice))
                return ServiceResult.FailKey("clinicsettings.priceRange");

            if (clinic.FollowUpPrice.HasValue &&
                (clinic.FollowUpPrice.Value < 0m || clinic.FollowUpPrice.Value > MaxPrice))
                return ServiceResult.FailKey("clinicsettings.priceRange");

            if (clinic.SlotMinutes < MinSlotMinutes || clinic.SlotMinutes > MaxSlotMinutes)
                return ServiceResult.Fail(L.T("clinicsettings.slotRange", MinSlotMinutes, MaxSlotMinutes));

            return ServiceResult.Ok();
        }

        /// <summary>Validates the doctor profile text section.</summary>
        public static ServiceResult ValidateDoctorProfile(Clinic? clinic)
        {
            if (clinic == null) return ServiceResult.FailKey("msg.invalidInput");

            if (!string.IsNullOrWhiteSpace(clinic.DoctorSpecialty) &&
                clinic.DoctorSpecialty.Trim().Length > MaxSpecialtyLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxSpecialtyLength));

            if (!string.IsNullOrWhiteSpace(clinic.DoctorBio) &&
                clinic.DoctorBio.Trim().Length > MaxProfileTextLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxProfileTextLength));

            if (!string.IsNullOrWhiteSpace(clinic.DoctorExperience) &&
                clinic.DoctorExperience.Trim().Length > MaxProfileTextLength)
                return ServiceResult.Fail(L.T("validation.maxLength", MaxProfileTextLength));

            return ServiceResult.Ok();
        }

        /// <summary>
        /// Validates the schedule. Rules:
        ///  - at most 14 rows (7 days x 2 shifts) and no duplicated day / shift,
        ///  - DayOfWeek 0 (Sunday) .. 6 (Saturday), ShiftNumber 1 or 2,
        ///  - 00:00 &lt;= OpenTime &lt; CloseTime &lt; 24:00 (no overnight shift),
        ///  - a shift lasts at least 5 minutes,
        ///  - shift 2 starts after shift 1 ends.
        /// </summary>
        public static ServiceResult ValidateSchedule(IReadOnlyList<ClinicScheduleShift>? shifts)
        {
            if (shifts == null) return ServiceResult.FailKey("msg.invalidInput");

            if (shifts.Count > 7 * 2)
                return ServiceResult.FailKey("clinicsettings.scheduleTooMany");

            var seen = new HashSet<(int Day, int Shift)>();
            var byDay = new Dictionary<int, List<ClinicScheduleShift>>();

            foreach (ClinicScheduleShift shift in shifts)
            {
                if (shift == null)
                    return ServiceResult.FailKey("msg.invalidInput");

                if (shift.DayOfWeek < 0 || shift.DayOfWeek > 6)
                    return ServiceResult.FailKey("clinicsettings.scheduleInvalidDay");

                if (shift.ShiftNumber != ClinicScheduleShift.FirstShift &&
                    shift.ShiftNumber != ClinicScheduleShift.SecondShift)
                    return ServiceResult.FailKey("clinicsettings.scheduleInvalidShift");

                if (shift.OpenTime < TimeSpan.Zero ||
                    shift.CloseTime >= TimeSpan.FromDays(1) ||
                    shift.CloseTime <= shift.OpenTime)
                    return ServiceResult.FailKey("clinicsettings.scheduleInvalidTimes");

                if (shift.CloseTime - shift.OpenTime < MinShiftDuration)
                    return ServiceResult.FailKey("clinicsettings.scheduleTooShort");

                if (!seen.Add((shift.DayOfWeek, shift.ShiftNumber)))
                    return ServiceResult.FailKey("clinicsettings.scheduleDuplicate");

                if (!byDay.TryGetValue(shift.DayOfWeek, out List<ClinicScheduleShift>? day))
                {
                    day = new List<ClinicScheduleShift>(2);
                    byDay[shift.DayOfWeek] = day;
                }
                day.Add(shift);
            }

            foreach (KeyValuePair<int, List<ClinicScheduleShift>> pair in byDay)
            {
                if (pair.Value.Count < 2) continue;

                ClinicScheduleShift? first = pair.Value.Find(s => s.ShiftNumber == ClinicScheduleShift.FirstShift);
                ClinicScheduleShift? second = pair.Value.Find(s => s.ShiftNumber == ClinicScheduleShift.SecondShift);

                if (first == null || second == null)
                    return ServiceResult.FailKey("clinicsettings.scheduleInvalidShift");

                if (second.OpenTime <= first.CloseTime)
                    return ServiceResult.FailKey("clinicsettings.scheduleOverlap");
            }

            return ServiceResult.Ok();
        }

        /// <summary>
        /// Validates an image (logo, doctor photo or gallery image):
        /// non-empty, at most <see cref="MaxImageSizeBytes"/>, and a real JPG / PNG
        /// according to its magic bytes. The detected content type is returned.
        /// </summary>
        public static ServiceResult ValidateImage(
            byte[]? data,
            string? declaredContentType,
            out string? detectedContentType)
        {
            detectedContentType = null;

            if (data == null || data.Length == 0)
                return ServiceResult.FailKey("clinicsettings.imageRequired");

            if (data.Length > MaxImageSizeBytes)
                return ServiceResult.FailKey("clinicsettings.imageTooLarge");

            detectedContentType = DetectImageContentType(data);
            if (detectedContentType == null)
                return ServiceResult.FailKey("clinicsettings.invalidImage");

            string? declared = NormalizeContentType(declaredContentType);
            if (declared != null && !string.Equals(declared, detectedContentType, StringComparison.Ordinal))
                return ServiceResult.FailKey("clinicsettings.imageTypeMismatch");

            return ServiceResult.Ok();
        }

        /// <summary>
        /// Detects the real content type from the magic bytes:
        /// PNG = 89 50 4E 47 0D 0A 1A 0A, JPEG = FF D8 FF.
        /// Returns null when the bytes are neither.
        /// </summary>
        public static string? DetectImageContentType(byte[]? data)
        {
            if (data == null) return null;

            if (data.Length >= 8 &&
                data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47 &&
                data[4] == 0x0D && data[5] == 0x0A && data[6] == 0x1A && data[7] == 0x0A)
                return PngContentType;

            if (data.Length >= 3 &&
                data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF)
                return JpegContentType;

            return null;
        }

        /// <summary>Canonical allowed content type, or null for anything else.</summary>
        public static string? NormalizeContentType(string? contentType)
        {
            if (string.IsNullOrWhiteSpace(contentType)) return null;

            string value = contentType.Trim().ToLowerInvariant();

            if (value == JpegContentType || value == "image/jpg") return JpegContentType;
            if (value == PngContentType) return PngContentType;

            return null;
        }

        // ------------------------------------------------------------------
        //  Helpers
        // ------------------------------------------------------------------
        /// <summary>
        /// Resolves the clinic that the operation targets and enforces the
        /// SettingsManage permission. A Doctor is always pinned to the session
        /// clinic; a SuperAdmin must pass a target clinic id.
        /// </summary>
        private static bool TryResolveClinicId(
            int? targetClinicId,
            out int clinicId,
            out string errorKey)
        {
            clinicId = 0;
            errorKey = string.Empty;

            if (!PermissionService.CurrentUserCan(Permission.SettingsManage))
            {
                errorKey = "msg.noPermission";
                return false;
            }

            if (Session.IsSuperAdmin)
            {
                if (!targetClinicId.HasValue || targetClinicId.Value <= 0)
                {
                    errorKey = "clinicsettings.targetRequired";
                    return false;
                }

                clinicId = targetClinicId.Value;
                return true;
            }

            int? sessionClinicId = Session.ClinicID;
            if (!sessionClinicId.HasValue || sessionClinicId.Value <= 0)
            {
                errorKey = "clinicsettings.noClinic";
                return false;
            }

            clinicId = sessionClinicId.Value;
            return true;
        }

        /// <summary>Writes one clinic-settings audit row (never contains binary data).</summary>
        private static Task AuditSectionAsync(int clinicId, string section, string details)
        {
            return AuditBLL.LogAsync(
                AuditBLL.ActionClinicSettingsUpdated,
                "Clinic settings (" + section + ") updated. " + details,
                tableName: "Clinics",
                recordId: clinicId,
                clinicId: clinicId);
        }

        /// <summary>Trims a text value and turns blanks into NULL.</summary>
        private static string? Normalize(string? value)
        {
            if (string.IsNullOrWhiteSpace(value)) return null;
            return value.Trim();
        }

        /// <summary>Length of an optional text value (used in audit details).</summary>
        private static int TextLength(string? value) => value?.Trim().Length ?? 0;

        /// <summary>Formats an optional number for the audit log.</summary>
        private static string FormatNullable(decimal? value) =>
            value.HasValue ? value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL";

        private static string FormatNullable(int? value) =>
            value.HasValue ? value.Value.ToString(System.Globalization.CultureInfo.InvariantCulture) : "NULL";

        /// <summary>
        /// Keeps only the file name (no folder), trims it and enforces the database
        /// limit. Returns false for an unusable name.
        /// </summary>
        private static bool TryNormalizeMediaFileName(string? fileName, out string safeFileName)
        {
            safeFileName = string.Empty;

            if (string.IsNullOrWhiteSpace(fileName)) return false;

            string name = fileName.Trim();
            try
            {
                name = Path.GetFileName(name);
            }
            catch (ArgumentException)
            {
                return false;
            }

            if (string.IsNullOrWhiteSpace(name) || name.Length > MaxMediaFileNameLength)
                return false;

            safeFileName = name;
            return true;
        }

        /// <summary>Lowest free SortOrder (1..4), or 0 when the gallery is full.</summary>
        private static int FirstFreeSortOrder(IReadOnlyList<ClinicMedia> existing)
        {
            for (int order = 1; order <= MaxMediaImages; order++)
            {
                bool used = false;
                foreach (ClinicMedia media in existing)
                {
                    if (media.SortOrder == order)
                    {
                        used = true;
                        break;
                    }
                }

                if (!used) return order;
            }

            return 0;
        }
    }
}
