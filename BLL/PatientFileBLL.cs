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
    /// Rules of the patient files module.
    ///
    ///  - the content lives in the database (PatientFiles.FileData, VARBINARY(MAX)),
    ///    never as a path on disk,
    ///  - only JPG / PNG / PDF up to 10 MB are accepted,
    ///  - the clinic always comes from <see cref="Session.ClinicID"/> and the patient
    ///    must belong to that clinic,
    ///  - reads need <see cref="Permission.PatientFilesView"/>, upload / delete need
    ///    <see cref="Permission.PatientFilesManage"/> (Doctor / SuperAdmin),
    ///  - upload, export and delete are written to AuditLog.
    /// </summary>
    public static class PatientFileBLL
    {
        /// <summary>Hard limit of one file (10 MB).</summary>
        public const long MaxFileSizeBytes = 10L * 1024L * 1024L;

        /// <summary>Extensions accepted by the module.</summary>
        public static readonly string[] AllowedExtensions = { ".jpg", ".jpeg", ".png", ".pdf" };

        // ------------------------------------------------------------------
        //  Reads
        // ------------------------------------------------------------------
        /// <summary>File metadata of one patient (content not loaded).</summary>
        public static async Task<ServiceResult<List<PatientFile>>> GetFilesAsync(int patientId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesView))
                return ServiceResult<List<PatientFile>>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<List<PatientFile>>.ErrorKey("files.noClinic");

            if (patientId <= 0)
                return ServiceResult<List<PatientFile>>.ErrorKey("prescriptions.validation.patientRequired");

            try
            {
                List<PatientFile> files = await PatientFileDAL
                    .GetListAsync(clinicId, patientId)
                    .ConfigureAwait(false);

                return ServiceResult<List<PatientFile>>.FromData(files);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load the files of patient " + patientId + ".", ex);
                return ServiceResult<List<PatientFile>>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>One file of the clinic WITH its content (used to view / export it).</summary>
        public static async Task<ServiceResult<PatientFile>> GetFileAsync(int fileId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesView))
                return ServiceResult<PatientFile>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PatientFile>.ErrorKey("files.noClinic");

            try
            {
                PatientFile? file = await PatientFileDAL
                    .GetByIdAsync(clinicId, fileId)
                    .ConfigureAwait(false);

                if (file == null || file.FileData == null || file.FileData.Length == 0)
                    return ServiceResult<PatientFile>.ErrorKey("msg.notFound");

                return ServiceResult<PatientFile>.FromData(file);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not load patient file " + fileId + ".", ex);
                return ServiceResult<PatientFile>.ErrorKey("msg.dataLoadFailed");
            }
        }

        /// <summary>Number of files and total size of one patient.</summary>
        public static async Task<ServiceResult<(int Count, long TotalBytes)>> GetStatsAsync(int patientId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesView))
                return ServiceResult<(int, long)>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<(int, long)>.ErrorKey("files.noClinic");

            try
            {
                (int Count, long TotalBytes) stats = await PatientFileDAL
                    .GetStatsAsync(clinicId, patientId)
                    .ConfigureAwait(false);

                return ServiceResult<(int, long)>.FromData(stats);
            }
            catch (Exception ex)
            {
                Logger.Error("Could not read the file statistics of patient " + patientId + ".", ex);
                return ServiceResult<(int, long)>.ErrorKey("msg.dataLoadFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Upload
        // ------------------------------------------------------------------
        /// <summary>
        /// Reads a file from disk and stores it inside the database.
        /// The size, the extension and the signature of the content are checked
        /// before anything is written.
        /// </summary>
        public static async Task<ServiceResult<PatientFile>> UploadAsync(
            int patientId,
            string? sourcePath,
            string? description)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
                return ServiceResult<PatientFile>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PatientFile>.ErrorKey("files.noClinic");

            if (patientId <= 0)
                return ServiceResult<PatientFile>.ErrorKey("prescriptions.validation.patientRequired");

            if (string.IsNullOrWhiteSpace(sourcePath) || !File.Exists(sourcePath))
                return ServiceResult<PatientFile>.ErrorKey("files.sourceMissing");

            User? currentUser = Session.CurrentUser;
            if (currentUser == null)
                return ServiceResult<PatientFile>.ErrorKey("msg.noPermission");

            try
            {
                // The patient must exist in the clinic (and must not be deleted).
                Patient? patient = await PatientDAL
                    .GetByIdAsync(clinicId, patientId)
                    .ConfigureAwait(false);

                if (patient == null)
                    return ServiceResult<PatientFile>.ErrorKey("prescriptions.validation.patientRequired");

                var info = new FileInfo(sourcePath);

                string extension = NormalizeExtension(info.Name);

                ServiceResult validation = ValidateSizeAndExtension(extension, info.Length);
                if (!validation.Success)
                    return ServiceResult<PatientFile>.Error(validation.Message);

                byte[] data = await File.ReadAllBytesAsync(sourcePath).ConfigureAwait(false);

                // Length can change between the check and the read; check again.
                validation = ValidateSizeAndExtension(extension, data.LongLength);
                if (!validation.Success)
                    return ServiceResult<PatientFile>.Error(validation.Message);

                if (!LooksLikeExpectedContent(extension, data))
                    return ServiceResult<PatientFile>.ErrorKey("files.invalidType");

                var file = new PatientFile
                {
                    ClinicID = clinicId,
                    PatientID = patientId,
                    FileName = info.Name,
                    FileType = extension.TrimStart('.'),
                    FileData = data,
                    Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                    UploadedBy = currentUser.UserID,
                    UploadedByName = currentUser.FullName,
                    UploadDate = DateTime.Now,
                    StoredSize = data.LongLength
                };

                int newId = await PatientFileDAL.InsertAsync(file).ConfigureAwait(false);
                if (newId <= 0)
                    return ServiceResult<PatientFile>.ErrorKey("msg.operationFailed");

                file.FileID = newId;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientFileUploaded,
                    "File '" + file.FileName + "' (" + file.FileType + ", " + data.LongLength +
                    " bytes) uploaded to patient '" + patient.FullName + "' (" + patientId + ").",
                    tableName: "PatientFiles",
                    recordId: newId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult<PatientFile>.FromData(file, L.T("files.saved"));
            }
            catch (UnauthorizedAccessException)
            {
                return ServiceResult<PatientFile>.ErrorKey("files.sourceMissing");
            }
            catch (IOException ex)
            {
                Logger.Error("Could not read the file '" + sourcePath + "'.", ex);
                return ServiceResult<PatientFile>.ErrorKey("files.readFailed");
            }
            catch (Exception ex)
            {
                Logger.Error("Could not upload the patient file '" + sourcePath + "'.", ex);
                return ServiceResult<PatientFile>.ErrorKey("msg.operationFailed");
            }
        }

        /// <summary>
        /// Stores an in-memory file inside the database. Used by the add / edit
        /// patient dialog, which keeps the files selected for a NEW patient in
        /// memory until the patient row exists (and by callers that already have
        /// the bytes). The same size / extension / signature rules as
        /// <see cref="UploadAsync"/> apply.
        /// </summary>
        public static async Task<ServiceResult<PatientFile>> UploadBytesAsync(
            int patientId,
            string? fileName,
            string? description,
            byte[]? data)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
                return ServiceResult<PatientFile>.ErrorKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult<PatientFile>.ErrorKey("files.noClinic");

            if (patientId <= 0)
                return ServiceResult<PatientFile>.ErrorKey("prescriptions.validation.patientRequired");

            if (string.IsNullOrWhiteSpace(fileName) || data == null || data.Length == 0)
                return ServiceResult<PatientFile>.ErrorKey("files.emptyFile");

            string safeName = Path.GetFileName(fileName.Trim());
            if (string.IsNullOrWhiteSpace(safeName))
                return ServiceResult<PatientFile>.ErrorKey("files.sourceMissing");

            if (safeName.Length > 255 || (description ?? string.Empty).Trim().Length > 255)
                return ServiceResult<PatientFile>.Error(L.T("validation.maxLength", 255));

            User? currentUser = Session.CurrentUser;
            if (currentUser == null)
                return ServiceResult<PatientFile>.ErrorKey("msg.noPermission");

            string extension = NormalizeExtension(safeName);

            ServiceResult validation = ValidateSizeAndExtension(extension, data.LongLength);
            if (!validation.Success)
                return ServiceResult<PatientFile>.Error(validation.Message);

            if (!LooksLikeExpectedContent(extension, data))
                return ServiceResult<PatientFile>.ErrorKey("files.invalidType");

            try
            {
                // The patient must exist in the clinic (and must not be deleted).
                Patient? patient = await PatientDAL
                    .GetByIdAsync(clinicId, patientId)
                    .ConfigureAwait(false);

                if (patient == null)
                    return ServiceResult<PatientFile>.ErrorKey("prescriptions.validation.patientRequired");

                var file = new PatientFile
                {
                    ClinicID = clinicId,
                    PatientID = patientId,
                    FileName = safeName,
                    FileType = extension.TrimStart('.'),
                    FileData = data,
                    Description = string.IsNullOrWhiteSpace(description) ? null : description.Trim(),
                    UploadedBy = currentUser.UserID,
                    UploadedByName = currentUser.FullName,
                    UploadDate = DateTime.Now,
                    StoredSize = data.LongLength
                };

                int newId = await PatientFileDAL.InsertAsync(file).ConfigureAwait(false);
                if (newId <= 0)
                    return ServiceResult<PatientFile>.ErrorKey("msg.operationFailed");

                file.FileID = newId;

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientFileUploaded,
                    "File '" + file.FileName + "' (" + file.FileType + ", " + data.LongLength +
                    " bytes) uploaded to patient '" + patient.FullName + "' (" + patientId + ").",
                    tableName: "PatientFiles",
                    recordId: newId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult<PatientFile>.FromData(file, L.T("files.saved"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not store the in-memory patient file '" + safeName + "'.", ex);
                return ServiceResult<PatientFile>.ErrorKey("msg.operationFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Export / delete
        // ------------------------------------------------------------------
        /// <summary>Writes one file of the database to disk (Save As / export).</summary>
        public static async Task<ServiceResult> ExportAsync(int fileId, string? targetPath)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesView))
                return ServiceResult.FailKey("msg.noPermission");

            if (string.IsNullOrWhiteSpace(targetPath))
                return ServiceResult.FailKey("files.targetRequired");

            ServiceResult<PatientFile> result = await GetFileAsync(fileId).ConfigureAwait(false);

            if (!result.Success || result.Data == null || result.Data.FileData == null)
                return ServiceResult.Fail(result.Message);

            PatientFile file = result.Data;

            try
            {
                string? folder = Path.GetDirectoryName(targetPath);

                if (!string.IsNullOrWhiteSpace(folder) && !Directory.Exists(folder))
                    Directory.CreateDirectory(folder);

                await File.WriteAllBytesAsync(targetPath, file.FileData).ConfigureAwait(false);

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientFileExported,
                    "File '" + file.FileName + "' (" + file.FileID + ") exported to '" + targetPath + "'.",
                    tableName: "PatientFiles",
                    recordId: file.FileID,
                    clinicId: file.ClinicID).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("files.exported"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not export patient file " + fileId + " to '" + targetPath + "'.", ex);
                return ServiceResult.FailKey("files.exportFailed");
            }
        }

        /// <summary>Deletes one file of the clinic permanently.</summary>
        public static async Task<ServiceResult> DeleteAsync(int fileId)
        {
            if (!PermissionService.CurrentUserCan(Permission.PatientFilesManage))
                return ServiceResult.FailKey("msg.noPermission");

            if (!TryGetClinicId(out int clinicId))
                return ServiceResult.FailKey("files.noClinic");

            try
            {
                PatientFile? file = await PatientFileDAL
                    .GetByIdAsync(clinicId, fileId)
                    .ConfigureAwait(false);

                if (file == null)
                    return ServiceResult.FailKey("msg.notFound");

                int affected = await PatientFileDAL
                    .DeleteAsync(clinicId, fileId)
                    .ConfigureAwait(false);

                if (affected == 0)
                    return ServiceResult.FailKey("msg.notFound");

                await AuditBLL.LogAsync(
                    AuditBLL.ActionPatientFileDeleted,
                    "File '" + file.FileName + "' (" + fileId + ") deleted from patient " + file.PatientID + ".",
                    tableName: "PatientFiles",
                    recordId: fileId,
                    clinicId: clinicId).ConfigureAwait(false);

                return ServiceResult.Ok(L.T("files.deleted"));
            }
            catch (Exception ex)
            {
                Logger.Error("Could not delete patient file " + fileId + ".", ex);
                return ServiceResult.FailKey("msg.deleteFailed");
            }
        }

        // ------------------------------------------------------------------
        //  Rules
        // ------------------------------------------------------------------
        /// <summary>Checks the size and the extension of a file (localized message).</summary>
        public static ServiceResult ValidateSizeAndExtension(string? extension, long sizeBytes)
        {
            string normalized = string.IsNullOrWhiteSpace(extension)
                ? string.Empty
                : extension.Trim().ToLowerInvariant();

            if (!normalized.StartsWith(".", StringComparison.Ordinal))
                normalized = "." + normalized;

            if (Array.IndexOf(AllowedExtensions, normalized) < 0)
                return ServiceResult.FailKey("files.invalidType");

            if (sizeBytes <= 0)
                return ServiceResult.FailKey("files.emptyFile");

            if (sizeBytes > MaxFileSizeBytes)
                return ServiceResult.FailKey("files.maxSize");

            return ServiceResult.Ok();
        }

        /// <summary>Lower-case extension with the leading dot (".jpg"), or an empty string.</summary>
        public static string NormalizeExtension(string? fileName)
        {
            if (string.IsNullOrWhiteSpace(fileName)) return string.Empty;

            string extension = Path.GetExtension(fileName);
            return string.IsNullOrWhiteSpace(extension) ? string.Empty : extension.ToLowerInvariant();
        }

        /// <summary>
        /// Verifies the magic bytes so a renamed .txt cannot be stored as .jpg.
        /// PDF: "%PDF"; PNG: 89 50 4E 47; JPG: FF D8 FF.
        /// </summary>
        public static bool LooksLikeExpectedContent(string extension, byte[]? data)
        {
            if (data == null || data.Length < 4) return false;

            string normalized = extension.ToLowerInvariant();

            if (normalized == ".pdf")
            {
                return data[0] == 0x25 && data[1] == 0x50 && data[2] == 0x44 && data[3] == 0x46;
            }

            if (normalized == ".png")
            {
                return data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;
            }

            if (normalized == ".jpg" || normalized == ".jpeg")
            {
                return data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;
            }

            return false;
        }

        /// <summary>True for the extensions that can be shown inside an image viewer.</summary>
        public static bool IsImage(string? fileType)
        {
            if (string.IsNullOrWhiteSpace(fileType)) return false;

            string value = fileType.Trim().ToLowerInvariant().TrimStart('.');

            return value == "jpg" || value == "jpeg" || value == "png";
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
    }
}
