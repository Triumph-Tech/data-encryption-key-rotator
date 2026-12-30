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
        public void Encrypt_UsesANewIvEachTime()
        {
            var plainBytes = Encoding.UTF8.GetBytes( "same text" );

            Assert.AreNotEqual( NormalEncryption.Encrypt( plainBytes, _key ), NormalEncryption.Encrypt( plainBytes, _key ) );
        }

        [TestMethod]
        public void TryDecrypt_RejectsTextThatIsNotValidUtf8()
        {
            var encrypted = NormalEncryption.Encrypt( new byte[] { 0x61, 0xFF, 0x62 }, _key );

            Assert.IsFalse( NormalEncryption.TryDecrypt( encrypted, _key, out _ ) );
        }

        [TestMethod]
        [DataRow( null )]
        [DataRow( "" )]
        [DataRow( "plain text" )]
        [DataRow( "EAAAAlooksLikeBase64ButIsNot" )]
        [DataRow( "EAAAA-1234 is a part number" )]
        public void TryDecrypt_RejectsAnythingElse( string value )
        {
            Assert.IsFalse( NormalEncryption.TryDecrypt( value, _key, out _ ) );
            Assert.IsFalse( PurposeEncryption.TryDecrypt( value, _key, "Any", out _ ) );
        }

        [TestMethod]
        public void Encrypt_RefusesEmptyText()
        {
            Assert.ThrowsException<ArgumentException>( () => NormalEncryption.Encrypt( new byte[0], _key ) );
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
