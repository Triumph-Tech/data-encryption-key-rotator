using System;

using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Scanning;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    public class ValueClassifierTests
    {
        private static readonly RockKey[] _keys = { new RockKey( "current" ), new RockKey( "old" ) };

        [TestMethod]
        [DataRow( "{0}", ValueMatch.Encrypted )]
        [DataRow( "token={0}&x=1", ValueMatch.InsideText )]
        [DataRow( "EAAAA-1 then {0}", ValueMatch.InsideText )]
        [DataRow( "the sample EAAAA is harmless", ValueMatch.NotDecrypted )]
        public void Classify_WithEitherKey( string format, object expected )
        {
            foreach ( var key in new[] { "current", "old" } )
            {
                foreach ( var encryption in new[] { EncryptionFormat.V1, EncryptionFormat.V2 } )
                {
                    Assert.AreEqual( expected, ValueClassifier.Classify( string.Format( format, TestSite.Encrypt( "a secret", key, encryption ) ), _keys ) );
                }
            }
        }

        [TestMethod]
        public void Classify_FindsEscapedValues()
        {
            var encrypted = EncryptWithSymbols();

            Assert.AreEqual( ValueMatch.InsideText, ValueClassifier.Classify( "https://example.com/?rckipid=" + Uri.EscapeDataString( encrypted ), _keys ) );
            Assert.AreEqual( ValueMatch.InsideText, ValueClassifier.Classify( "{\"a\":\"" + encrypted.Replace( "+", "\\u002B" ).Replace( "/", "\\/" ) + "\"}", _keys ) );
        }

        [TestMethod]
        [DataRow( EncryptionFormat.V1 )]
        [DataRow( EncryptionFormat.V2 )]
        public void Classify_RecognizesPurposeSpecificValues( EncryptionFormat format )
        {
            var encrypted = PurposeEncryption.Encrypt( new byte[] { 65 }, _keys[0], "Unknown.Purpose", format );

            Assert.AreEqual( ValueMatch.ForPurpose, ValueClassifier.Classify( encrypted, _keys ) );
        }

        [TestMethod]
        public void Classify_DoesNotTrustAnotherKey()
        {
            Assert.AreEqual( ValueMatch.NotDecrypted, ValueClassifier.Classify( "EAAAADbP/z3FDTp/6DW2xArZIdFd8Ext/KuA80OiGqEUvEcu", _keys ) );
        }

        private static string EncryptWithSymbols()
        {
            while ( true )
            {
                // 210 characters always makes Base64 that ends in "=".
                var encrypted = TestSite.Encrypt( new string( 'x', 210 ), "current" );

                if ( encrypted.Contains( "+" ) && encrypted.Contains( "/" ) )
                {
                    return encrypted;
                }
            }
        }
    }
}
