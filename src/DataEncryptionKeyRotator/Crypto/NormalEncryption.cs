using System;
using System.Security.Cryptography;
using System.Text;

namespace DataEncryptionKeyRotator.Crypto
{
    /// <summary>
    /// Rock's v1 encryption format, used by every 17.x release.
    /// </summary>
    /// <remarks>
    /// Stored as Base64 of a 4-byte IV length, the IV, then AES-256-CBC
    /// encrypted UTF-8. Decrypted values stay as bytes, because turning them
    /// into text and back could change them.
    /// </remarks>
    public static class NormalEncryption
    {
        /// <summary>
        /// Every encrypted value starts with this, because the IV length is always 16.
        /// </summary>
        public const string Prefix = "EAAAA";

        private const int IvLength = 16;

        private const int BlockLength = 16;

        private const int HeaderLength = sizeof( int ) + IvLength;

        private static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding( false, true );

        /// <summary>
        /// Encrypts a value with a new random IV.
        /// </summary>
        public static string Encrypt( byte[] plainBytes, RockKey key ) => Encrypt( plainBytes, key.EncryptionKey, CreateIv );

        /// <summary>
        /// Decrypts a value. Returns <c>false</c> if it is damaged, or if this key didn't encrypt it.
        /// </summary>
        /// <remarks>
        /// The format has no integrity check, so about 1 in 250 values also
        /// passes the padding check with the wrong key. Requiring valid UTF-8
        /// rejects almost all of those.
        /// </remarks>
        public static bool TryDecrypt( string encrypted, RockKey key, out byte[] plainBytes ) => TryDecrypt( encrypted, key.EncryptionKey, out plainBytes );

        internal static string Encrypt( byte[] plainBytes, byte[] encryptionKey, Func<byte[]> createIv )
        {
            // Rock never encrypts empty text. It saves an empty string instead.
            if ( plainBytes == null || plainBytes.Length == 0 )
            {
                throw new ArgumentException( "There is nothing to encrypt.", nameof( plainBytes ) );
            }

            while ( true )
            {
                var stored = EncryptWithIv( plainBytes, encryptionKey, createIv() );

                // Rock 18.2.0 and later treat any value ending in "V2" as the
                // newer format, so they couldn't read this one.
                if ( stored[stored.Length - 2] != 'V' || stored[stored.Length - 1] != '2' )
                {
                    return Convert.ToBase64String( stored );
                }
            }
        }

        internal static byte[] EncryptWithIv( byte[] plainBytes, byte[] encryptionKey, byte[] iv )
        {
            using ( var aes = CreateAes( encryptionKey, iv ) )
            using ( var encryptor = aes.CreateEncryptor() )
            {
                var encryptedBytes = encryptor.TransformFinalBlock( plainBytes, 0, plainBytes.Length );
                var stored = new byte[HeaderLength + encryptedBytes.Length];

                BitConverter.GetBytes( IvLength ).CopyTo( stored, 0 );
                iv.CopyTo( stored, sizeof( int ) );
                encryptedBytes.CopyTo( stored, HeaderLength );

                return stored;
            }
        }

        internal static bool TryDecrypt( string encrypted, byte[] encryptionKey, out byte[] plainBytes )
        {
            plainBytes = null;

            if ( !TryParse( encrypted, out var stored ) )
            {
                return false;
            }

            var iv = new byte[IvLength];
            Buffer.BlockCopy( stored, sizeof( int ), iv, 0, IvLength );

            try
            {
                using ( var aes = CreateAes( encryptionKey, iv ) )
                using ( var decryptor = aes.CreateDecryptor() )
                {
                    var decrypted = decryptor.TransformFinalBlock( stored, HeaderLength, stored.Length - HeaderLength );

                    _strictUtf8.GetCharCount( decrypted );

                    // Rock never encrypts empty text, so this is a wrong key.
                    if ( decrypted.Length == 0 )
                    {
                        return false;
                    }

                    plainBytes = decrypted;
                    return true;
                }
            }
            catch ( CryptographicException )
            {
                return false;
            }
            catch ( DecoderFallbackException )
            {
                return false;
            }
        }

        private static bool TryParse( string encrypted, out byte[] stored )
        {
            stored = null;

            if ( encrypted == null || !encrypted.StartsWith( Prefix, StringComparison.Ordinal ) )
            {
                return false;
            }

            try
            {
                stored = Convert.FromBase64String( encrypted );
            }
            catch ( FormatException )
            {
                return false;
            }

            return stored.Length > HeaderLength
                && ( stored.Length - HeaderLength ) % BlockLength == 0
                && BitConverter.ToInt32( stored, 0 ) == IvLength;
        }

        private static Aes CreateAes( byte[] encryptionKey, byte[] iv )
        {
            var aes = Aes.Create();

            aes.Mode = CipherMode.CBC;
            aes.Padding = PaddingMode.PKCS7;
            aes.Key = encryptionKey;
            aes.IV = iv;

            return aes;
        }

        internal static byte[] CreateIv()
        {
            var iv = new byte[IvLength];

            using ( var random = RandomNumberGenerator.Create() )
            {
                random.GetBytes( iv );
            }

            return iv;
        }
    }
}
