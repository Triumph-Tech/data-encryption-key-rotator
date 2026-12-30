using System;
using System.Linq;
using System.Security.Cryptography;
using System.Text;

namespace DataEncryptionKeyRotator.Crypto
{
    /// <summary>
    /// Rock's normal encryption, in both of its formats.
    /// </summary>
    /// <remarks>
    /// <para>
    /// V1 is stored as Base64 of a 4-byte IV length, the IV, then AES-256-CBC
    /// encrypted UTF-8. V2 adds an authentication code and "V2" to the end,
    /// uses keys derived from the v1 key, and starts the text with a byte
    /// order mark. Its extra 34 bytes mean that a value's length always shows
    /// which format it has.
    /// </para>
    /// <para>
    /// Decrypted values stay as bytes, because turning them into text and back
    /// could change them. They never include the byte order mark that v2 adds.
    /// </para>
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

        private const int CodeLength = 32;

        private static readonly byte[] _v2Footer = Encoding.ASCII.GetBytes( "V2" );

        private static readonly byte[] _v2KeyLabel = Encoding.UTF8.GetBytes( "Rock.Security.Encryption.v2" );

        private static readonly byte[] _byteOrderMark = Encoding.UTF8.GetPreamble();

        private static readonly UTF8Encoding _strictUtf8 = new UTF8Encoding( false, true );

        /// <summary>
        /// Encrypts a value with a new random IV.
        /// </summary>
        public static string Encrypt( byte[] plainBytes, RockKey key, EncryptionFormat format ) => Encrypt( plainBytes, key.EncryptionKey, format, CreateIv );

        /// <summary>
        /// Decrypts a value in either format. Returns <c>false</c> if it is damaged, or if this key didn't encrypt it.
        /// </summary>
        /// <remarks>
        /// V1 has no integrity check, so about 1 in 250 values also passes the
        /// padding check with the wrong key. Requiring valid UTF-8 rejects
        /// almost all of those.
        /// </remarks>
        public static bool TryDecrypt( string encrypted, RockKey key, out byte[] plainBytes, out EncryptionFormat format ) => TryDecrypt( encrypted, key.EncryptionKey, out plainBytes, out format );

        internal static string Encrypt( byte[] plainBytes, byte[] encryptionKey, EncryptionFormat format, Func<byte[]> createIv )
        {
            // Rock never encrypts empty text. It saves an empty string instead.
            if ( plainBytes == null || plainBytes.Length == 0 )
            {
                throw new ArgumentException( "There is nothing to encrypt.", nameof( plainBytes ) );
            }

            while ( true )
            {
                var stored = EncryptWithIv( plainBytes, encryptionKey, format, createIv() );

                // Rock 18.2.0 and later treat any value ending in "V2" as v2, so they couldn't read a v1 value that does.
                if ( format == EncryptionFormat.V2 || !HasV2Footer( stored ) )
                {
                    return Convert.ToBase64String( stored );
                }
            }
        }

        internal static byte[] EncryptWithIv( byte[] plainBytes, byte[] encryptionKey, EncryptionFormat format, byte[] iv )
        {
            var header = BitConverter.GetBytes( IvLength ).Concat( iv );

            if ( format == EncryptionFormat.V1 )
            {
                return header.Concat( EncryptAes( plainBytes, encryptionKey, iv ) ).ToArray();
            }

            var (aesKey, codeKey) = DeriveV2Keys( encryptionKey );
            var data = header.Concat( EncryptAes( _byteOrderMark.Concat( plainBytes ).ToArray(), aesKey, iv ) ).ToArray();

            return data.Concat( ComputeHmac( codeKey, data ) ).Concat( _v2Footer ).ToArray();
        }

        internal static bool TryDecrypt( string encrypted, byte[] encryptionKey, out byte[] plainBytes, out EncryptionFormat format )
        {
            plainBytes = null;

            if ( !TryParse( encrypted, out var stored, out format ) )
            {
                return false;
            }

            if ( format == EncryptionFormat.V1 )
            {
                return TryDecryptText( stored, stored.Length, encryptionKey, out plainBytes );
            }

            var (aesKey, codeKey) = DeriveV2Keys( encryptionKey );
            var dataLength = stored.Length - CodeLength - _v2Footer.Length;

            if ( !ComputeHmac( codeKey, stored.Take( dataLength ).ToArray() ).SequenceEqual( stored.Skip( dataLength ).Take( CodeLength ) )
                || !TryDecryptText( stored, dataLength, aesKey, out var text ) )
            {
                return false;
            }

            if ( text.Take( _byteOrderMark.Length ).SequenceEqual( _byteOrderMark ) )
            {
                text = text.Skip( _byteOrderMark.Length ).ToArray();
            }

            plainBytes = text.Length == 0 ? null : text;
            return plainBytes != null;
        }

        private static bool TryDecryptText( byte[] stored, int dataLength, byte[] aesKey, out byte[] plainBytes )
        {
            plainBytes = null;

            var iv = new byte[IvLength];
            Buffer.BlockCopy( stored, sizeof( int ), iv, 0, IvLength );

            try
            {
                using ( var aes = CreateAes( aesKey, iv ) )
                using ( var decryptor = aes.CreateDecryptor() )
                {
                    var decrypted = decryptor.TransformFinalBlock( stored, HeaderLength, dataLength - HeaderLength );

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

        private static bool TryParse( string encrypted, out byte[] stored, out EncryptionFormat format )
        {
            stored = null;
            format = EncryptionFormat.V1;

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

            if ( BitConverter.ToInt32( stored, 0 ) != IvLength )
            {
                return false;
            }

            if ( HasWholeBlocks( stored.Length - HeaderLength ) )
            {
                return true;
            }

            format = EncryptionFormat.V2;

            return HasWholeBlocks( stored.Length - HeaderLength - CodeLength - _v2Footer.Length ) && HasV2Footer( stored );
        }

        private static bool HasWholeBlocks( int length ) => length > 0 && length % BlockLength == 0;

        private static bool HasV2Footer( byte[] stored ) => stored[stored.Length - 2] == _v2Footer[0] && stored[stored.Length - 1] == _v2Footer[1];

        /// <summary>
        /// Derives the two v2 keys with HKDF-SHA256.
        /// </summary>
        private static (byte[] AesKey, byte[] CodeKey) DeriveV2Keys( byte[] encryptionKey )
        {
            var secret = ComputeHmac( RockKey.SaltBytes, encryptionKey );
            var aesKey = ComputeHmac( secret, _v2KeyLabel.Concat( new byte[] { 1 } ).ToArray() );
            var codeKey = ComputeHmac( secret, aesKey.Concat( _v2KeyLabel ).Concat( new byte[] { 2 } ).ToArray() );

            return (aesKey, codeKey);
        }

        private static byte[] ComputeHmac( byte[] key, byte[] data )
        {
            using ( var hmac = new HMACSHA256( key ) )
            {
                return hmac.ComputeHash( data );
            }
        }

        private static byte[] EncryptAes( byte[] plainBytes, byte[] aesKey, byte[] iv )
        {
            using ( var aes = CreateAes( aesKey, iv ) )
            using ( var encryptor = aes.CreateEncryptor() )
            {
                return encryptor.TransformFinalBlock( plainBytes, 0, plainBytes.Length );
            }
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
