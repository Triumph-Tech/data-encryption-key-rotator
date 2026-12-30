using System;
using System.Security.Cryptography;
using System.Text;

using HashidsNet;

namespace DataEncryptionKeyRotator.Crypto
{
    /// <summary>
    /// One <c>DataEncryptionKey</c>, with everything Rock derives from it.
    /// </summary>
    public sealed class RockKey
    {
        private const string Salt = "rsduYVC2leenXKTLYLkO9qsWU95HGCvWlbXcBTjtrj5dBJ7RPeGYiw7U3lZE+LWkT+jGrLP9deRMc8sUHJtc/wu2l4vANBx5f+p1zpRwQ2bB/E6Ta8k7haPiTRc4wYhrmWMrg8VfQ4MhAsSlijIfT9u+DszEkB2ba2k0FIPMSWk=";

        internal static byte[] SaltBytes { get; } = Encoding.ASCII.GetBytes( Salt );

        private const int KeyTextByteCount = 128;

        private const int IdKeySaltLength = 40;

        private const int IdKeyMinimumLength = 10;

        private readonly Hashids _hashids;

        /// <param name="keyText">The setting exactly as it appears in <c>web.config</c>.</param>
        public RockKey( string keyText )
        {
            if ( string.IsNullOrWhiteSpace( keyText ) )
            {
                throw new ArgumentException( "The key is blank.", nameof( keyText ) );
            }

            // Rock uses the defaults here: 1000 iterations with SHA1.
            using ( var derive = new Rfc2898DeriveBytes( keyText, SaltBytes ) )
            {
                EncryptionKey = derive.GetBytes( 32 );
            }

            Fingerprint = Sha256.GetHex( Encoding.UTF8.GetBytes( keyText ) );

            _hashids = new Hashids( keyText.Substring( 0, Math.Min( keyText.Length, IdKeySaltLength ) ), IdKeyMinimumLength );
        }

        /// <summary>
        /// Creates the text of a new random key, in the same format as Rock's installer.
        /// </summary>
        public static string CreateKeyText()
        {
            var bytes = new byte[KeyTextByteCount];

            using ( var random = RandomNumberGenerator.Create() )
            {
                random.GetNonZeroBytes( bytes );
            }

            return Convert.ToBase64String( bytes );
        }

        /// <summary>
        /// Identifies the key without revealing it.
        /// </summary>
        public string Fingerprint { get; }

        /// <summary>
        /// The AES key for the v1 format. The v2 keys are derived from it.
        /// </summary>
        internal byte[] EncryptionKey { get; }

        /// <summary>
        /// Gets the key to use in place of <see cref="EncryptionKey"/> for values encrypted for one purpose.
        /// </summary>
        internal byte[] GetPurposeEncryptionKey( string purpose ) => DerivePurposeKey( "Encryption", purpose );

        /// <summary>
        /// Gets the key for the authentication code on values encrypted for one purpose.
        /// </summary>
        internal byte[] GetPurposeAuthenticationKey( string purpose ) => DerivePurposeKey( "Authentication", purpose );

        /// <summary>
        /// Gets the IdKey for an Id.
        /// </summary>
        public string GetIdKey( int id )
        {
            // Hashids returns an empty string for a negative number.
            if ( id < 0 )
            {
                throw new ArgumentOutOfRangeException( nameof( id ) );
            }

            return _hashids.Encode( id );
        }

        /// <summary>
        /// Gets the Id from an IdKey. Returns <c>false</c> if this key didn't make it.
        /// </summary>
        public bool TryGetId( string idKey, out int id )
        {
            var ids = string.IsNullOrEmpty( idKey ) ? Array.Empty<int>() : _hashids.Decode( idKey );

            id = ids.Length == 1 ? ids[0] : 0;

            return ids.Length == 1;
        }

        private byte[] DerivePurposeKey( string use, string purpose )
        {
            using ( var hmac = new HMACSHA256( EncryptionKey ) )
            {
                return hmac.ComputeHash( Encoding.UTF8.GetBytes( $"Rock.Encryption.Purpose.{use}:{purpose}" ) );
            }
        }
    }
}
