using System;
using System.Text;

using DataEncryptionKeyRotator.Crypto;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    /// <summary>
    /// Behavior the Rock samples can't show.
    /// </summary>
    [TestClass]
    public class CryptoTests
    {
        private static readonly RockKey _key = new RockKey( "a made-up key" );

        [TestMethod]
        [DataRow( EncryptionFormat.V1 )]
        [DataRow( EncryptionFormat.V2 )]
        public void Encrypt_UsesANewIvEachTime( EncryptionFormat format )
        {
            var plainBytes = Encoding.UTF8.GetBytes( "same text" );

            Assert.AreNotEqual( NormalEncryption.Encrypt( plainBytes, _key, format ), NormalEncryption.Encrypt( plainBytes, _key, format ) );
        }

        [TestMethod]
        [DataRow( EncryptionFormat.V1 )]
        [DataRow( EncryptionFormat.V2 )]
        public void TryDecrypt_RejectsTextThatIsNotValidUtf8( EncryptionFormat format )
        {
            var encrypted = NormalEncryption.Encrypt( new byte[] { 0x61, 0xFF, 0x62 }, _key, format );

            Assert.IsFalse( NormalEncryption.TryDecrypt( encrypted, _key, out _, out _ ) );
        }

        [TestMethod]
        public void V2_IsNeverReadableAfterAnyChange()
        {
            var stored = Convert.FromBase64String( NormalEncryption.Encrypt( Encoding.UTF8.GetBytes( "secret" ), _key, EncryptionFormat.V2 ) );

            for ( var i = 0; i < stored.Length; i++ )
            {
                var changed = ( byte[] ) stored.Clone();
                changed[i] ^= 1;

                Assert.IsFalse( NormalEncryption.TryDecrypt( Convert.ToBase64String( changed ), _key, out _, out _ ), $"Byte {i}" );
            }
        }

        [TestMethod]
        [DataRow( null )]
        [DataRow( "" )]
        [DataRow( "plain text" )]
        [DataRow( "EAAAAlooksLikeBase64ButIsNot" )]
        [DataRow( "EAAAA-1234 is a part number" )]
        public void TryDecrypt_RejectsAnythingElse( string value )
        {
            Assert.IsFalse( NormalEncryption.TryDecrypt( value, _key, out _, out _ ) );
            Assert.IsFalse( PurposeEncryption.TryDecrypt( value, _key, "Any", out _, out _ ) );
        }

        [TestMethod]
        public void Encrypt_RefusesEmptyText()
        {
            Assert.ThrowsException<ArgumentException>( () => NormalEncryption.Encrypt( new byte[0], _key, EncryptionFormat.V1 ) );
        }

        [TestMethod]
        [DataRow( null )]
        [DataRow( "" )]
        [DataRow( "not an IdKey" )]
        [DataRow( "abc" )]
        [DataRow( "123" )]
        public void TryGetId_RejectsAnythingElse( string idKey )
        {
            Assert.IsFalse( _key.TryGetId( idKey, out _ ) );
        }

        [TestMethod]
        public void TryGetId_RejectsAnIdKeyFromAnotherKey()
        {
            Assert.IsFalse( _key.TryGetId( new RockKey( "another made-up key" ).GetIdKey( 12345 ), out _ ) );
        }
    }
}
