using System;
using System.Security.Cryptography;
using System.Text;

namespace ClinicManagement.Helpers
{
    /// <summary>
    /// PBKDF2 password hashing (HMAC-SHA256).
    ///
    /// Format:
    ///   Salt : 32 random bytes, Base64
    ///   Hash : 32 bytes, Base64
    ///   Iterations : 150 000 (requirement: 100 000+)
    ///
    /// MD5 / SHA1 are never used.
    /// </summary>
    public static class PasswordHasher
    {
        /// <summary>PBKDF2 iteration count (requirement: at least 100 000).</summary>
        public const int Iterations = 150_000;

        /// <summary>Salt length in bytes.</summary>
        public const int SaltSizeBytes = 32;

        /// <summary>Derived key length in bytes.</summary>
        public const int HashSizeBytes = 32;

        /// <summary>Minimum accepted password length.</summary>
        public const int MinimumPasswordLength = 8;

        private const string PlaceholderMarker = "PLACEHOLDER";

        /// <summary>
        /// Creates a new random salt and the matching PBKDF2 hash.
        /// </summary>
        public static (string Hash, string Salt) CreateHash(string password)
        {
            if (string.IsNullOrEmpty(password))
                throw new ArgumentException("Password must not be empty.", nameof(password));

            byte[] salt = RandomNumberGenerator.GetBytes(SaltSizeBytes);
            byte[] hash = Derive(password, salt);

            return (Convert.ToBase64String(hash), Convert.ToBase64String(salt));
        }

        /// <summary>
        /// Verifies a password against the stored hash and salt.
        /// Returns false (never throws) for malformed stored values.
        /// </summary>
        public static bool Verify(string? password, string? storedHash, string? storedSalt)
        {
            if (string.IsNullOrEmpty(password) ||
                string.IsNullOrEmpty(storedHash) ||
                string.IsNullOrEmpty(storedSalt))
            {
                return false;
            }

            if (IsPlaceholder(storedHash) || IsPlaceholder(storedSalt))
                return false;

            try
            {
                byte[] salt = Convert.FromBase64String(storedSalt);
                byte[] expected = Convert.FromBase64String(storedHash);
                if (salt.Length == 0 || expected.Length == 0) return false;

                byte[] actual = Rfc2898DeriveBytes.Pbkdf2(
                    Encoding.UTF8.GetBytes(password),
                    salt,
                    Iterations,
                    HashAlgorithmName.SHA256,
                    expected.Length);

                return CryptographicOperations.FixedTimeEquals(actual, expected);
            }
            catch
            {
                return false;
            }
        }

        /// <summary>
        /// True when the stored value is still the Phase 1 placeholder and the
        /// account therefore cannot log in until a real password is set.
        /// </summary>
        public static bool IsPlaceholder(string? storedValue)
        {
            return !string.IsNullOrEmpty(storedValue) &&
                   storedValue.IndexOf(PlaceholderMarker, StringComparison.OrdinalIgnoreCase) >= 0;
        }

        /// <summary>Creates a random Base64 salt (used by "reset password" flows).</summary>
        public static string GenerateSalt() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(SaltSizeBytes));

        /// <summary>
        /// Basic password policy check.
        /// </summary>
        public static bool MeetsPolicy(string? password, out string errorKey)
        {
            if (string.IsNullOrWhiteSpace(password))
            {
                errorKey = "login.required";
                return false;
            }

            if (password.Length < MinimumPasswordLength)
            {
                errorKey = "login.passwordTooShort";
                return false;
            }

            errorKey = string.Empty;
            return true;
        }

        /// <summary>PBKDF2-HMAC-SHA256 derivation.</summary>
        private static byte[] Derive(string password, byte[] salt)
        {
            return Rfc2898DeriveBytes.Pbkdf2(
                Encoding.UTF8.GetBytes(password),
                salt,
                Iterations,
                HashAlgorithmName.SHA256,
                HashSizeBytes);
        }
    }
}
