using System;
using ClinicManagement.Helpers;

namespace ClinicManagement.BLL
{
    /// <summary>
    /// Result of a BLL operation that has no return value.
    /// The BLL never shows message boxes: it returns a result and the UI decides
    /// how to present it (localized message, highlight, etc.).
    /// </summary>
    public class ServiceResult
    {
        public bool Success { get; protected set; }

        /// <summary>Localized message (empty when there is nothing to show).</summary>
        public string Message { get; protected set; } = string.Empty;

        public static ServiceResult Ok(string? message = null) =>
            new ServiceResult { Success = true, Message = message ?? string.Empty };

        public static ServiceResult Fail(string message) =>
            new ServiceResult { Success = false, Message = message ?? string.Empty };

        /// <summary>Failure with a localized message taken from the dictionary.</summary>
        public static ServiceResult FailKey(string key) =>
            new ServiceResult { Success = false, Message = L.T(key) };
    }

    /// <summary>
    /// Result of a BLL operation that returns data.
    /// </summary>
    public sealed class ServiceResult<T> : ServiceResult
    {
        public T? Data { get; private set; }

        public static ServiceResult<T> FromData(T data, string? message = null) =>
            new ServiceResult<T> { Success = true, Data = data, Message = message ?? string.Empty };

        public static ServiceResult<T> Error(string message) =>
            new ServiceResult<T> { Success = false, Message = message ?? string.Empty };

        public static ServiceResult<T> ErrorKey(string key) =>
            new ServiceResult<T> { Success = false, Message = L.T(key) };
    }
}
