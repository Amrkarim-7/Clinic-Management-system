using System;
using System.Collections.Generic;
using System.Data;
using System.Threading.Tasks;
using ClinicManagement.Models;
using Microsoft.Data.SqlClient;

namespace ClinicManagement.DAL
{
    /// <summary>
    /// Data access for the clinic settings of Stage 5 (part A).
    ///
    /// Sections:
    ///  - general information  : name, phone, addresses, binary logo metadata,
    ///  - location / Google   : map URL, coordinates, place id, rating,
    ///  - prices / slots      : exam price, follow-up price, slot minutes,
    ///  - doctor profile      : bio, specialty, experience, binary photo,
    ///  - schedule            : dbo.ClinicScheduleShift (0 = Sunday ... 6 = Saturday),
    ///  - media gallery       : dbo.ClinicMedia (maximum 4 images per clinic).
    ///
    /// Rules:
    ///  - every statement is parameterized,
    ///  - every statement filters by <c>ClinicID = @ClinicID</c>; the caller (BLL)
    ///    resolves that id from the session or from a SuperAdmin's target clinic,
    ///  - binary data is never part of a list query; it is loaded / written by the
    ///    dedicated image and media methods,
    ///  - ordinary reads never load the VARBINARY columns, so the grids and the
    ///    future public API stay light.
    ///
    /// The binary columns are written as one VARBINARY(MAX) parameter (Size = -1).
    /// </summary>
    public static class ClinicSettingsDAL
    {
        // ------------------------------------------------------------------
        //  General information
        // ------------------------------------------------------------------
        private const string GeneralColumns = @"
SELECT ClinicID,
       ClinicName,
       Address,
       AddressText,
       Phone,
       LogoPath,
       LogoContentType,
       IsActive,
       SlotMinutes
FROM dbo.Clinics";

        /// <summary>Loads the general information of one clinic (no binary data).</summary>
        public static Task<Clinic?> GetGeneralAsync(int clinicId)
        {
            const string sql = GeneralColumns + @"
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false)
                    ? MapGeneral(reader)
                    : (Clinic?)null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Saves the general information. LogoPath is intentionally NOT touched:
        /// the legacy column stays exactly as it was and the new logo lives in
        /// LogoData (see <see cref="UpdateLogoAsync"/>).
        /// </summary>
        public static Task<int> UpdateGeneralAsync(Clinic clinic)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET ClinicName  = @ClinicName,
    Address     = @Address,
    AddressText = @AddressText,
    Phone       = @Phone
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinic.ClinicID),
                Db.Param("@ClinicName", SqlDbType.NVarChar, clinic.ClinicName),
                Db.Param("@Address", SqlDbType.NVarChar, clinic.Address),
                Db.Param("@AddressText", SqlDbType.NVarChar, clinic.AddressText),
                Db.Param("@Phone", SqlDbType.NVarChar, clinic.Phone));
        }

        // ------------------------------------------------------------------
        //  Location / Google data
        // ------------------------------------------------------------------
        private const string LocationColumns = @"
SELECT ClinicID,
       AddressText,
       GoogleMapsUrl,
       Latitude,
       Longitude,
       GooglePlaceId,
       GoogleRating,
       GoogleReviewCount,
       GoogleRatingSyncedAt
FROM dbo.Clinics";

        /// <summary>Loads the location / Google information of one clinic.</summary>
        public static Task<Clinic?> GetLocationAsync(int clinicId)
        {
            const string sql = LocationColumns + @"
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false)
                    ? MapLocation(reader)
                    : (Clinic?)null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Saves the location / Google information. The detailed address
        /// (<c>AddressText</c>) belongs to the location card of the screen, so it
        /// is written by the same statement.
        /// </summary>
        public static Task<int> UpdateLocationAsync(Clinic clinic)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET AddressText         = @AddressText,
    GoogleMapsUrl       = @GoogleMapsUrl,
    Latitude            = @Latitude,
    Longitude           = @Longitude,
    GooglePlaceId       = @GooglePlaceId,
    GoogleRating        = @GoogleRating,
    GoogleReviewCount   = @GoogleReviewCount,
    GoogleRatingSyncedAt = @GoogleRatingSyncedAt
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinic.ClinicID),
                Db.Param("@AddressText", SqlDbType.NVarChar, clinic.AddressText),
                Db.Param("@GoogleMapsUrl", SqlDbType.NVarChar, clinic.GoogleMapsUrl),
                CoordinateParam("@Latitude", clinic.Latitude),
                CoordinateParam("@Longitude", clinic.Longitude),
                Db.Param("@GooglePlaceId", SqlDbType.NVarChar, clinic.GooglePlaceId),
                RatingParam("@GoogleRating", clinic.GoogleRating),
                IntParam("@GoogleReviewCount", clinic.GoogleReviewCount),
                Db.ParamDate("@GoogleRatingSyncedAt", clinic.GoogleRatingSyncedAt));
        }

        // ------------------------------------------------------------------
        //  Prices / slot length
        // ------------------------------------------------------------------
        private const string PriceColumns = @"
SELECT ClinicID,
       ExamPrice,
       FollowUpPrice,
       SlotMinutes
FROM dbo.Clinics";

        /// <summary>Loads the price / slot settings of one clinic.</summary>
        public static Task<Clinic?> GetPricesAsync(int clinicId)
        {
            const string sql = PriceColumns + @"
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false)
                    ? MapPrices(reader)
                    : (Clinic?)null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Saves the price / slot settings.</summary>
        public static Task<int> UpdatePricesAsync(Clinic clinic)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET ExamPrice     = @ExamPrice,
    FollowUpPrice = @FollowUpPrice,
    SlotMinutes   = @SlotMinutes
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinic.ClinicID),
                MoneyParam("@ExamPrice", clinic.ExamPrice),
                MoneyParam("@FollowUpPrice", clinic.FollowUpPrice),
                Db.Param("@SlotMinutes", SqlDbType.Int, clinic.SlotMinutes));
        }

        // ------------------------------------------------------------------
        //  Doctor public profile
        // ------------------------------------------------------------------
        private const string DoctorColumns = @"
SELECT ClinicID,
       DoctorBio,
       DoctorSpecialty,
       DoctorExperience,
       DoctorPhotoContentType
FROM dbo.Clinics";

        /// <summary>Loads the doctor profile text (the photo is loaded separately).</summary>
        public static Task<Clinic?> GetDoctorProfileAsync(int clinicId)
        {
            const string sql = DoctorColumns + @"
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false)
                    ? MapDoctorProfile(reader)
                    : (Clinic?)null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Saves the doctor profile text (the photo is saved separately).</summary>
        public static Task<int> UpdateDoctorProfileAsync(Clinic clinic)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET DoctorBio         = @DoctorBio,
    DoctorSpecialty   = @DoctorSpecialty,
    DoctorExperience  = @DoctorExperience
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinic.ClinicID),
                Db.Param("@DoctorBio", SqlDbType.NVarChar, clinic.DoctorBio),
                Db.Param("@DoctorSpecialty", SqlDbType.NVarChar, clinic.DoctorSpecialty),
                Db.Param("@DoctorExperience", SqlDbType.NVarChar, clinic.DoctorExperience));
        }

        // ------------------------------------------------------------------
        //  Binary logo / doctor photo
        // ------------------------------------------------------------------
        /// <summary>Loads the binary logo of the clinic (null when the clinic does not exist).</summary>
        public static Task<ClinicImage?> GetLogoAsync(int clinicId)
        {
            const string sql = @"
SELECT LogoData, LogoContentType
FROM dbo.Clinics
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    if (!await reader.ReadAsync().ConfigureAwait(false))
                        return (ClinicImage?)null;

                    int iData = reader.GetOrdinal("LogoData");
                    int iType = reader.GetOrdinal("LogoContentType");
                    return new ClinicImage
                    {
                        Data = reader.IsDBNull(iData) ? null : (byte[])reader[iData],
                        ContentType = reader.IsDBNull(iType) ? null : reader.GetString(iType)
                    };
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Writes (or clears, when <paramref name="data"/> is null) the binary logo.
        /// LogoPath is not touched.
        /// </summary>
        public static Task<int> UpdateLogoAsync(int clinicId, byte[]? data, string? contentType)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET LogoData        = @LogoData,
    LogoContentType = @LogoContentType
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                BinaryParam("@LogoData", data),
                Db.Param("@LogoContentType", SqlDbType.NVarChar,
                    data == null || data.Length == 0 ? null : contentType));
        }

        /// <summary>Loads the binary doctor photo (null when the clinic does not exist).</summary>
        public static Task<ClinicImage?> GetDoctorPhotoAsync(int clinicId)
        {
            const string sql = @"
SELECT DoctorPhotoData, DoctorPhotoContentType
FROM dbo.Clinics
WHERE ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    if (!await reader.ReadAsync().ConfigureAwait(false))
                        return (ClinicImage?)null;

                    int iData = reader.GetOrdinal("DoctorPhotoData");
                    int iType = reader.GetOrdinal("DoctorPhotoContentType");
                    return new ClinicImage
                    {
                        Data = reader.IsDBNull(iData) ? null : (byte[])reader[iData],
                        ContentType = reader.IsDBNull(iType) ? null : reader.GetString(iType)
                    };
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Writes (or clears) the binary doctor photo.</summary>
        public static Task<int> UpdateDoctorPhotoAsync(int clinicId, byte[]? data, string? contentType)
        {
            const string sql = @"
UPDATE dbo.Clinics
SET DoctorPhotoData        = @DoctorPhotoData,
    DoctorPhotoContentType = @DoctorPhotoContentType
WHERE ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                BinaryParam("@DoctorPhotoData", data),
                Db.Param("@DoctorPhotoContentType", SqlDbType.NVarChar,
                    data == null || data.Length == 0 ? null : contentType));
        }

        // ------------------------------------------------------------------
        //  Schedule
        // ------------------------------------------------------------------
        /// <summary>Loads every shift of the clinic, ordered by day and shift.</summary>
        public static Task<List<ClinicScheduleShift>> GetScheduleAsync(int clinicId)
        {
            const string sql = @"
SELECT ShiftID, ClinicID, DayOfWeek, ShiftNumber, OpenTime, CloseTime
FROM dbo.ClinicScheduleShift
WHERE ClinicID = @ClinicID
ORDER BY DayOfWeek, ShiftNumber";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var shifts = new List<ClinicScheduleShift>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                    {
                        shifts.Add(new ClinicScheduleShift
                        {
                            ShiftID = reader.GetInt32(reader.GetOrdinal("ShiftID")),
                            ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                            DayOfWeek = reader.GetInt32(reader.GetOrdinal("DayOfWeek")),
                            ShiftNumber = reader.GetInt32(reader.GetOrdinal("ShiftNumber")),
                            OpenTime = reader.GetFieldValue<TimeSpan>(reader.GetOrdinal("OpenTime")),
                            CloseTime = reader.GetFieldValue<TimeSpan>(reader.GetOrdinal("CloseTime"))
                        });
                    }
                    return shifts;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>
        /// Replaces the whole schedule of one clinic in ONE transaction.
        /// An empty list means "no rows" = the clinic uses the legacy default
        /// behaviour (08:00 - 21:45) in the BLL.
        /// Returns the number of inserted rows.
        /// </summary>
        public static async Task<int> ReplaceScheduleAsync(
            int clinicId,
            IReadOnlyList<ClinicScheduleShift> shifts)
        {
            if (shifts == null) throw new ArgumentNullException(nameof(shifts));

            int inserted = 0;

            await Db.ExecuteInTransactionAsync(async scope =>
            {
                const string deleteSql = @"
DELETE FROM dbo.ClinicScheduleShift
WHERE ClinicID = @ClinicID";

                await scope.ExecuteNonQueryAsync(
                    deleteSql,
                    Db.Param("@ClinicID", SqlDbType.Int, clinicId)).ConfigureAwait(false);

                const string insertSql = @"
INSERT INTO dbo.ClinicScheduleShift
    (ClinicID, DayOfWeek, ShiftNumber, OpenTime, CloseTime)
VALUES
    (@ClinicID, @DayOfWeek, @ShiftNumber, @OpenTime, @CloseTime)";

                foreach (ClinicScheduleShift shift in shifts)
                {
                    inserted += await scope.ExecuteNonQueryAsync(
                        insertSql,
                        Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                        Db.Param("@DayOfWeek", SqlDbType.Int, shift.DayOfWeek),
                        Db.Param("@ShiftNumber", SqlDbType.Int, shift.ShiftNumber),
                        TimeParam("@OpenTime", shift.OpenTime),
                        TimeParam("@CloseTime", shift.CloseTime)).ConfigureAwait(false);
                }
            }).ConfigureAwait(false);

            return inserted;
        }

        // ------------------------------------------------------------------
        //  Media gallery (maximum 4 images, enforced by the BLL and a UNIQUE index)
        // ------------------------------------------------------------------
        /// <summary>Loads the metadata of the gallery (no image bytes).</summary>
        public static Task<List<ClinicMedia>> GetMediaListAsync(int clinicId)
        {
            const string sql = @"
SELECT MediaID,
       ClinicID,
       SortOrder,
       FileName,
       ContentType,
       UploadedAt,
       DATALENGTH(FileData) AS StoredSize
FROM dbo.ClinicMedia
WHERE ClinicID = @ClinicID
ORDER BY SortOrder";

            return Db.ExecuteReaderAsync(
                sql,
                async reader =>
                {
                    var media = new List<ClinicMedia>();
                    while (await reader.ReadAsync().ConfigureAwait(false))
                        media.Add(MapMediaMetadata(reader));
                    return media;
                },
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Loads one media row WITH its image bytes (clinic-scoped).</summary>
        public static Task<ClinicMedia?> GetMediaFileAsync(int clinicId, int mediaId)
        {
            const string sql = @"
SELECT MediaID,
       ClinicID,
       SortOrder,
       FileName,
       ContentType,
       FileData,
       UploadedAt,
       DATALENGTH(FileData) AS StoredSize
FROM dbo.ClinicMedia
WHERE MediaID = @MediaID
  AND ClinicID = @ClinicID";

            return Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false)
                    ? MapMediaFile(reader)
                    : (ClinicMedia?)null,
                Db.Param("@MediaID", SqlDbType.Int, mediaId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        /// <summary>Number of images of the clinic.</summary>
        public static async Task<int> CountMediaAsync(int clinicId)
        {
            const string sql = "SELECT COUNT(*) FROM dbo.ClinicMedia WHERE ClinicID = @ClinicID";

            return await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId)).ConfigureAwait(false);
        }

        /// <summary>True when another image of the clinic already uses this SortOrder.</summary>
        public static async Task<bool> MediaSortOrderExistsAsync(
            int clinicId,
            int sortOrder,
            int? excludeMediaId = null)
        {
            const string sql = @"
SELECT COUNT(*)
FROM dbo.ClinicMedia
WHERE ClinicID  = @ClinicID
  AND SortOrder = @SortOrder
  AND (@ExcludeMediaID IS NULL OR MediaID <> @ExcludeMediaID)";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId),
                Db.Param("@SortOrder", SqlDbType.Int, sortOrder),
                Db.ParamInt("@ExcludeMediaID", excludeMediaId)).ConfigureAwait(false);

            return count > 0;
        }

        /// <summary>Inserts one image and returns the new MediaID.</summary>
        public static async Task<int> InsertMediaAsync(ClinicMedia media)
        {
            const string sql = @"
INSERT INTO dbo.ClinicMedia
    (ClinicID, SortOrder, FileName, ContentType, FileData)
VALUES
    (@ClinicID, @SortOrder, @FileName, @ContentType, @FileData);

SELECT CAST(SCOPE_IDENTITY() AS INT);";

            return await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, media.ClinicID),
                Db.Param("@SortOrder", SqlDbType.Int, media.SortOrder),
                Db.Param("@FileName", SqlDbType.NVarChar, media.FileName),
                Db.Param("@ContentType", SqlDbType.NVarChar, media.ContentType),
                BinaryParam("@FileData", media.FileData)).ConfigureAwait(false);
        }

        /// <summary>
        /// Updates one image of the clinic. When <see cref="ClinicMedia.FileData"/>
        /// is null the stored bytes are kept (metadata-only edit).
        /// </summary>
        public static Task<int> UpdateMediaAsync(ClinicMedia media)
        {
            const string sql = @"
UPDATE dbo.ClinicMedia
SET SortOrder   = @SortOrder,
    FileName    = @FileName,
    ContentType = @ContentType,
    FileData    = CASE WHEN @FileData IS NULL THEN FileData ELSE @FileData END
WHERE MediaID = @MediaID
  AND ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@MediaID", SqlDbType.Int, media.MediaID),
                Db.Param("@ClinicID", SqlDbType.Int, media.ClinicID),
                Db.Param("@SortOrder", SqlDbType.Int, media.SortOrder),
                Db.Param("@FileName", SqlDbType.NVarChar, media.FileName),
                Db.Param("@ContentType", SqlDbType.NVarChar, media.ContentType),
                BinaryParam("@FileData", media.FileData));
        }

        /// <summary>Deletes one image of the clinic.</summary>
        public static Task<int> DeleteMediaAsync(int clinicId, int mediaId)
        {
            const string sql = @"
DELETE FROM dbo.ClinicMedia
WHERE MediaID = @MediaID
  AND ClinicID = @ClinicID";

            return Db.ExecuteNonQueryAsync(
                sql,
                Db.Param("@MediaID", SqlDbType.Int, mediaId),
                Db.Param("@ClinicID", SqlDbType.Int, clinicId));
        }

        // ------------------------------------------------------------------
        //  Public read (for the future booking API - no API is built here)
        // ------------------------------------------------------------------
        /// <summary>True when the clinic exists (used for SuperAdmin target checks).</summary>
        public static async Task<bool> ClinicExistsAsync(int clinicId)
        {
            const string sql = "SELECT COUNT(*) FROM dbo.Clinics WHERE ClinicID = @ClinicID";

            int count = await Db.ExecuteScalarAsync<int>(
                sql,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId)).ConfigureAwait(false);

            return count > 0;
        }

        /// <summary>
        /// Reads the public profile of one clinic: general information, location,
        /// prices, doctor profile, schedule metadata and gallery metadata. No
        /// binary data, no patient data and no financial data.
        /// </summary>
        public static async Task<ClinicPublicProfile?> GetPublicProfileAsync(int clinicId)
        {
            const string sql = @"
SELECT ClinicID,
       ClinicName,
       Address,
       AddressText,
       Phone,
       IsActive,
       LogoContentType,
       CASE WHEN LogoData IS NULL THEN CAST(0 AS BIT) ELSE CAST(1 AS BIT) END AS HasLogo,
       GoogleMapsUrl,
       Latitude,
       Longitude,
       GooglePlaceId,
       GoogleRating,
       GoogleReviewCount,
       GoogleRatingSyncedAt,
       ExamPrice,
       FollowUpPrice,
       SlotMinutes,
       DoctorBio,
       DoctorSpecialty,
       DoctorExperience,
       DoctorPhotoContentType,
       CASE WHEN DoctorPhotoData IS NULL THEN CAST(0 AS BIT) ELSE CAST(1 AS BIT) END AS HasDoctorPhoto
FROM dbo.Clinics
WHERE ClinicID = @ClinicID";

            ClinicPublicProfile? profile = await Db.ExecuteReaderAsync(
                sql,
                async reader => await reader.ReadAsync().ConfigureAwait(false)
                    ? MapPublicProfile(reader)
                    : (ClinicPublicProfile?)null,
                Db.Param("@ClinicID", SqlDbType.Int, clinicId)).ConfigureAwait(false);

            if (profile == null) return null;

            profile.Schedule = await GetScheduleAsync(clinicId).ConfigureAwait(false);
            profile.UsesDefaultSchedule = profile.Schedule.Count == 0;
            profile.Media = await GetMediaListAsync(clinicId).ConfigureAwait(false);
            return profile;
        }

        // ------------------------------------------------------------------
        //  Mapping
        // ------------------------------------------------------------------
        private static Clinic MapGeneral(SqlDataReader reader)
        {
            int iAddress = reader.GetOrdinal("Address");
            int iAddressText = reader.GetOrdinal("AddressText");
            int iPhone = reader.GetOrdinal("Phone");
            int iLogoPath = reader.GetOrdinal("LogoPath");
            int iLogoType = reader.GetOrdinal("LogoContentType");

            return new Clinic
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                ClinicName = reader.GetString(reader.GetOrdinal("ClinicName")),
                Address = reader.IsDBNull(iAddress) ? null : reader.GetString(iAddress),
                AddressText = reader.IsDBNull(iAddressText) ? null : reader.GetString(iAddressText),
                Phone = reader.IsDBNull(iPhone) ? null : reader.GetString(iPhone),
                LogoPath = reader.IsDBNull(iLogoPath) ? null : reader.GetString(iLogoPath),
                LogoContentType = reader.IsDBNull(iLogoType) ? null : reader.GetString(iLogoType),
                IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                SlotMinutes = reader.GetInt32(reader.GetOrdinal("SlotMinutes"))
            };
        }

        private static Clinic MapLocation(SqlDataReader reader)
        {
            int iAddressText = reader.GetOrdinal("AddressText");
            int iUrl = reader.GetOrdinal("GoogleMapsUrl");
            int iLatitude = reader.GetOrdinal("Latitude");
            int iLongitude = reader.GetOrdinal("Longitude");
            int iPlaceId = reader.GetOrdinal("GooglePlaceId");
            int iRating = reader.GetOrdinal("GoogleRating");
            int iReviewCount = reader.GetOrdinal("GoogleReviewCount");
            int iSyncedAt = reader.GetOrdinal("GoogleRatingSyncedAt");

            return new Clinic
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                AddressText = reader.IsDBNull(iAddressText) ? null : reader.GetString(iAddressText),
                GoogleMapsUrl = reader.IsDBNull(iUrl) ? null : reader.GetString(iUrl),
                Latitude = reader.IsDBNull(iLatitude) ? null : reader.GetDecimal(iLatitude),
                Longitude = reader.IsDBNull(iLongitude) ? null : reader.GetDecimal(iLongitude),
                GooglePlaceId = reader.IsDBNull(iPlaceId) ? null : reader.GetString(iPlaceId),
                GoogleRating = reader.IsDBNull(iRating) ? null : reader.GetDecimal(iRating),
                GoogleReviewCount = reader.IsDBNull(iReviewCount) ? null : reader.GetInt32(iReviewCount),
                GoogleRatingSyncedAt = reader.IsDBNull(iSyncedAt) ? null : reader.GetDateTime(iSyncedAt)
            };
        }

        private static Clinic MapPrices(SqlDataReader reader)
        {
            int iExam = reader.GetOrdinal("ExamPrice");
            int iFollowUp = reader.GetOrdinal("FollowUpPrice");

            return new Clinic
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                ExamPrice = reader.IsDBNull(iExam) ? null : reader.GetDecimal(iExam),
                FollowUpPrice = reader.IsDBNull(iFollowUp) ? null : reader.GetDecimal(iFollowUp),
                SlotMinutes = reader.GetInt32(reader.GetOrdinal("SlotMinutes"))
            };
        }

        private static Clinic MapDoctorProfile(SqlDataReader reader)
        {
            int iBio = reader.GetOrdinal("DoctorBio");
            int iSpecialty = reader.GetOrdinal("DoctorSpecialty");
            int iExperience = reader.GetOrdinal("DoctorExperience");
            int iPhotoType = reader.GetOrdinal("DoctorPhotoContentType");

            return new Clinic
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                DoctorBio = reader.IsDBNull(iBio) ? null : reader.GetString(iBio),
                DoctorSpecialty = reader.IsDBNull(iSpecialty) ? null : reader.GetString(iSpecialty),
                DoctorExperience = reader.IsDBNull(iExperience) ? null : reader.GetString(iExperience),
                DoctorPhotoContentType = reader.IsDBNull(iPhotoType) ? null : reader.GetString(iPhotoType)
            };
        }

        private static ClinicMedia MapMediaMetadata(SqlDataReader reader)
        {
            return new ClinicMedia
            {
                MediaID = reader.GetInt32(reader.GetOrdinal("MediaID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                SortOrder = reader.GetInt32(reader.GetOrdinal("SortOrder")),
                FileName = reader.GetString(reader.GetOrdinal("FileName")),
                ContentType = reader.GetString(reader.GetOrdinal("ContentType")),
                UploadedAt = reader.GetDateTime(reader.GetOrdinal("UploadedAt")),
                StoredSize = reader.IsDBNull(reader.GetOrdinal("StoredSize"))
                    ? 0
                    : reader.GetInt64(reader.GetOrdinal("StoredSize"))
            };
        }

        private static ClinicMedia MapMediaFile(SqlDataReader reader)
        {
            int iData = reader.GetOrdinal("FileData");

            return new ClinicMedia
            {
                MediaID = reader.GetInt32(reader.GetOrdinal("MediaID")),
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                SortOrder = reader.GetInt32(reader.GetOrdinal("SortOrder")),
                FileName = reader.GetString(reader.GetOrdinal("FileName")),
                ContentType = reader.GetString(reader.GetOrdinal("ContentType")),
                UploadedAt = reader.GetDateTime(reader.GetOrdinal("UploadedAt")),
                StoredSize = reader.IsDBNull(reader.GetOrdinal("StoredSize"))
                    ? 0
                    : reader.GetInt64(reader.GetOrdinal("StoredSize")),
                FileData = reader.IsDBNull(iData) ? null : (byte[])reader[iData]
            };
        }

        private static ClinicPublicProfile MapPublicProfile(SqlDataReader reader)
        {
            int iAddress = reader.GetOrdinal("Address");
            int iAddressText = reader.GetOrdinal("AddressText");
            int iPhone = reader.GetOrdinal("Phone");
            int iLogoType = reader.GetOrdinal("LogoContentType");
            int iMapsUrl = reader.GetOrdinal("GoogleMapsUrl");
            int iLatitude = reader.GetOrdinal("Latitude");
            int iLongitude = reader.GetOrdinal("Longitude");
            int iPlaceId = reader.GetOrdinal("GooglePlaceId");
            int iRating = reader.GetOrdinal("GoogleRating");
            int iReviewCount = reader.GetOrdinal("GoogleReviewCount");
            int iSyncedAt = reader.GetOrdinal("GoogleRatingSyncedAt");
            int iExam = reader.GetOrdinal("ExamPrice");
            int iFollowUp = reader.GetOrdinal("FollowUpPrice");
            int iBio = reader.GetOrdinal("DoctorBio");
            int iSpecialty = reader.GetOrdinal("DoctorSpecialty");
            int iExperience = reader.GetOrdinal("DoctorExperience");
            int iPhotoType = reader.GetOrdinal("DoctorPhotoContentType");

            return new ClinicPublicProfile
            {
                ClinicID = reader.GetInt32(reader.GetOrdinal("ClinicID")),
                ClinicName = reader.GetString(reader.GetOrdinal("ClinicName")),
                Address = reader.IsDBNull(iAddress) ? null : reader.GetString(iAddress),
                AddressText = reader.IsDBNull(iAddressText) ? null : reader.GetString(iAddressText),
                Phone = reader.IsDBNull(iPhone) ? null : reader.GetString(iPhone),
                IsActive = reader.GetBoolean(reader.GetOrdinal("IsActive")),
                LogoContentType = reader.IsDBNull(iLogoType) ? null : reader.GetString(iLogoType),
                HasLogo = reader.GetBoolean(reader.GetOrdinal("HasLogo")),
                GoogleMapsUrl = reader.IsDBNull(iMapsUrl) ? null : reader.GetString(iMapsUrl),
                Latitude = reader.IsDBNull(iLatitude) ? null : reader.GetDecimal(iLatitude),
                Longitude = reader.IsDBNull(iLongitude) ? null : reader.GetDecimal(iLongitude),
                GooglePlaceId = reader.IsDBNull(iPlaceId) ? null : reader.GetString(iPlaceId),
                GoogleRating = reader.IsDBNull(iRating) ? null : reader.GetDecimal(iRating),
                GoogleReviewCount = reader.IsDBNull(iReviewCount) ? null : reader.GetInt32(iReviewCount),
                GoogleRatingSyncedAt = reader.IsDBNull(iSyncedAt) ? null : reader.GetDateTime(iSyncedAt),
                ExamPrice = reader.IsDBNull(iExam) ? null : reader.GetDecimal(iExam),
                FollowUpPrice = reader.IsDBNull(iFollowUp) ? null : reader.GetDecimal(iFollowUp),
                SlotMinutes = reader.GetInt32(reader.GetOrdinal("SlotMinutes")),
                DoctorBio = reader.IsDBNull(iBio) ? null : reader.GetString(iBio),
                DoctorSpecialty = reader.IsDBNull(iSpecialty) ? null : reader.GetString(iSpecialty),
                DoctorExperience = reader.IsDBNull(iExperience) ? null : reader.GetString(iExperience),
                DoctorPhotoContentType = reader.IsDBNull(iPhotoType) ? null : reader.GetString(iPhotoType),
                HasDoctorPhoto = reader.GetBoolean(reader.GetOrdinal("HasDoctorPhoto"))
            };
        }

        // ------------------------------------------------------------------
        //  Typed parameter helpers
        // ------------------------------------------------------------------
        private static SqlParameter MoneyParam(string name, decimal? value)
        {
            return new SqlParameter(name, SqlDbType.Decimal)
            {
                Precision = 10,
                Scale = 2,
                Value = value.HasValue ? value.Value : DBNull.Value
            };
        }

        private static SqlParameter CoordinateParam(string name, decimal? value)
        {
            return new SqlParameter(name, SqlDbType.Decimal)
            {
                Precision = 9,
                Scale = 6,
                Value = value.HasValue ? value.Value : DBNull.Value
            };
        }

        private static SqlParameter RatingParam(string name, decimal? value)
        {
            return new SqlParameter(name, SqlDbType.Decimal)
            {
                Precision = 2,
                Scale = 1,
                Value = value.HasValue ? value.Value : DBNull.Value
            };
        }

        private static SqlParameter IntParam(string name, int? value)
        {
            return new SqlParameter(name, SqlDbType.Int)
            {
                Value = value.HasValue ? value.Value : DBNull.Value
            };
        }

        private static SqlParameter TimeParam(string name, TimeSpan value)
        {
            return new SqlParameter(name, SqlDbType.Time) { Value = value };
        }

        private static SqlParameter BinaryParam(string name, byte[]? value)
        {
            return new SqlParameter(name, SqlDbType.VarBinary, -1)
            {
                Value = value != null && value.Length > 0 ? value : DBNull.Value
            };
        }
    }
}
