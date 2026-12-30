using System;
using System.Security.Cryptography;
using System.Text;

namespace DataEncryptionKeyRotator.Crypto
{
    /// <summary>
    /// Rock's purpose-specific encryption: a normal encrypted value, a
    /// period, then an authentication code. Rock added it in 17.11.0.
    /// </summary>
    public static class PurposeEncryption
    {
        private const char Separator = '.';

        /// <summary>
        /// Encrypts a value for one purpose, with a new random IV.
        /// </summary>
        public static string Encrypt( byte[] plainBytes, RockKey key, string purpose, EncryptionFormat format ) => Encrypt( plainBytes, key, purpose, format, NormalEncryption.CreateIv );

        /// <summary>
        /// Decrypts a value. Returns <c>false</c> if it is damaged, or if it was made with another key or purpose.
        /// </summary>
        public static bool TryDecrypt( string encrypted, RockKey key, string purpose, out byte[] plainBytes, out EncryptionFormat format )
        {
            plainBytes = null;
            format = EncryptionFormat.V1;

            var separatorIndex = encrypted?.LastIndexOf( Separator ) ?? -1;

            if ( separatorIndex <= 0 )
            {
                return false;
            }

            var encryptedText = encrypted.Substring( 0, separatorIndex );
            var code = encrypted.Substring( separatorIndex + 1 );

            return string.Equals( code, ComputeCode( encryptedText, key, purpose ), StringComparison.Ordinal )
                && NormalEncryption.TryDecrypt( encryptedText, key.GetPurposeEncryptionKey( purpose ), out plainBytes, out format );
        }

        internal static string Encrypt( byte[] plainBytes, RockKey key, string purpose, EncryptionFormat format, Func<byte[]> createIv )
        {
            var encryptedText = NormalEncryption.Encrypt( plainBytes, key.GetPurposeEncryptionKey( purpose ), format, createIv );

            return encryptedText + Separator + ComputeCode( encryptedText, key, purpose );
        }

        private static string ComputeCode( string encryptedText, RockKey key, string purpose )
        {
            using ( var hmac = new HMACSHA256( key.GetPurposeAuthenticationKey( purpose ) ) )
            {
                return Convert.ToBase64String( hmac.ComputeHash( Encoding.UTF8.GetBytes( encryptedText ) ) );
            }
        }
    }
}
