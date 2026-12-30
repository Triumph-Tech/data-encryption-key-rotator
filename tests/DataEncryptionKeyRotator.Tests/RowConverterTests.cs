using System.Linq;
using System.Text;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    public class RowConverterTests
    {
        private const string Purpose = "Test.Purpose";

        /// <summary>
        /// Decrypts to valid text with both "current" and "old". Made by choosing the IV, because one appears by chance only about once in millions.
        /// </summary>
        private const string ReadableByBothKeys = "EAAAABs1JlqVFVOFpDPPPypVznZKfPu30j1O32FUHAWsIppL";

        private static readonly RockKey _current = new RockKey( "current" );

        private static readonly RockKey _old = new RockKey( "old" );

        private static readonly RockKey _new = new RockKey( "new" );

        private static readonly Shape _normal = Shape.Whole( Encrypted.Normal );

        private static readonly Shape _either = Shape.Whole( Encrypted.Normal, Encrypted.ForPurpose( Purpose ) );

        private static readonly Shape _mentions = Shape.Mentions( new IdKeyKind( "PersonAlias", canBeDead: true ) );

        private static readonly Shape _groupTypes = Shape.CommaList( new IdKeyKind( "GroupType" ) );

        [TestMethod]
        public void Normal_ConvertsFromEveryOldKey()
        {
            foreach ( var key in new[] { _current, _old } )
            {
                Assert.AreEqual( "\uFEFFsecret é 😀", Decrypt( ConvertOne( Encrypt( "\uFEFFsecret é 😀", key ), _normal ) ) );
            }
        }

        [TestMethod]
        [DataRow( "plain text" )]
        [DataRow( "000-77-7777" )]
        [DataRow( "{\"apiKey\":\"Connected Services settings, before Rock 19.8.1\"}" )]
        public void PlainText_IsLeftAlone( string text )
        {
            Assert.AreEqual( RowOutcome.PlainText, Convert( text, _normal ).Outcome );
        }

        [TestMethod]
        public void UnreadableValues_AreUndecryptable()
        {
            Assert.AreEqual( ProblemReason.Undecryptable, Convert( Encrypt( "secret", new RockKey( "unknown to this site 1" ) ), _normal ).Problem );
            Assert.AreEqual( ProblemReason.Undecryptable, Convert( Encrypt( "secret", _current ).Substring( 0, 40 ), _normal ).Problem );
            Assert.AreEqual( ProblemReason.Undecryptable, Convert( "EAAAA", _normal ).Problem );

            // The normal kind can't convert a purpose-specific value.
            Assert.AreEqual( ProblemReason.Undecryptable, Convert( EncryptForPurpose( "secret", Purpose ), _normal ).Problem );
        }

        [TestMethod]
        public void ValueThatTwoKeysCanRead_IsAmbiguous()
        {
            Assert.AreEqual( ProblemReason.Ambiguous, Convert( ReadableByBothKeys, _normal ).Problem );
        }

        [TestMethod]
        [DataRow( "<span class=\"mention\" data-identifier=\"{0}\">@Ted Decker</span>" )]
        [DataRow( "\r\n Hi <span data-identifier='{0}' class='mention'>@A</span>\n\n<div><SPAN CLASS=Mention title=\"a > b\" DATA-IDENTIFIER = {0} >@B</SPAN></div> 😀&nbsp;<br> " )]
        [DataRow( "1 < 2 <span class=\"mention\" data-identifier=\"{0}\" data-identifier=\"second\">@A</span><span class=\"mention\" data-identifier=\"deleted\">@B</span>" )]
        public void Mention_ChangesOnlyTheIdKey( string note )
        {
            Assert.AreEqual( string.Format( note, _new.GetIdKey( 14 ) ), ConvertOne( string.Format( note, _current.GetIdKey( 14 ) ), _mentions ) );
        }

        [TestMethod]
        [DataRow( "Hi {0}" )]
        [DataRow( "<span class=\"mention\">{0}</span>" )]
        [DataRow( "<span class=\"mention other\" data-identifier=\"{0}\">@A</span>" )]
        [DataRow( "<div class=\"mention\" data-identifier=\"{0}\">@A</div>" )]
        [DataRow( "&lt;span class=\"mention\" data-identifier=\"{0}\"&gt;" )]
        [DataRow( "<span class=\"mention\" data-identifier=\"{0}x\">@A</span>" )]
        [DataRow( "<span class=\"mention\" data-identifier=\"\">@A</span>" )]
        public void TextThatRockDoesNotReadAsAMention_IsLeftAlone( string note )
        {
            Assert.AreEqual( RowOutcome.PlainText, Convert( string.Format( note, _current.GetIdKey( 14 ) ), _mentions ).Outcome );
        }

        [TestMethod]
        public void SameKeyListedTwice_IsNotAmbiguous()
        {
            var context = new ConversionContext( new[] { _current, new RockKey( "current" ) }, _new, ( table, id ) => true );

            Assert.AreEqual( RowOutcome.Converted, RowConverter.Convert( Encrypt( "secret", _current ), _normal, null, context ).Outcome );
        }

        [TestMethod]
        public void DoubleEncryption_ConvertsBothLayers()
        {
            var result = Convert( Encrypt( Encrypt( "secret", _old ), _current ), _normal );

            Assert.IsTrue( result.HasDoubleEncryption );
            Assert.AreEqual( "secret", Decrypt( Decrypt( result.NewText ) ) );
        }

        [TestMethod]
        [DataRow( EncryptionFormat.V1, EncryptionFormat.V1 )]
        [DataRow( EncryptionFormat.V1, EncryptionFormat.V2 )]
        [DataRow( EncryptionFormat.V2, EncryptionFormat.V1 )]
        [DataRow( EncryptionFormat.V2, EncryptionFormat.V2 )]
        public void EachLayer_KeepsItsFormat( EncryptionFormat inner, EncryptionFormat outer )
        {
            var result = Convert( Encrypt( Encrypt( "secret", _old, inner ), _current, outer ), _normal );

            Assert.IsTrue( result.HasDoubleEncryption );
            Assert.IsTrue( NormalEncryption.TryDecrypt( result.NewText, _new, out var innerBytes, out var newOuter ) );
            Assert.IsTrue( NormalEncryption.TryDecrypt( Encoding.UTF8.GetString( innerBytes ), _new, out var plain, out var newInner ) );
            Assert.AreEqual( "secret", Encoding.UTF8.GetString( plain ) );
            Assert.AreEqual( (inner, outer), (newInner, newOuter) );
        }

        [TestMethod]
        [DataRow( EncryptionFormat.V1 )]
        [DataRow( EncryptionFormat.V2 )]
        public void PurposeSpecificValue_KeepsItsFormat( EncryptionFormat format )
        {
            var converted = ConvertOne( EncryptForPurpose( "secret", Purpose, format ), _either );

            Assert.IsTrue( PurposeEncryption.TryDecrypt( converted, _new, Purpose, out var plain, out var newFormat ) );
            Assert.AreEqual( "secret", Encoding.UTF8.GetString( plain ) );
            Assert.AreEqual( format, newFormat );
        }

        [TestMethod]
        public void EncryptedTextThatOnlyLooksEncrypted_IsKept()
        {
            var result = Convert( Encrypt( "EAAAA is how it starts", _current ), _normal );

            Assert.IsFalse( result.HasDoubleEncryption );
            Assert.AreEqual( "EAAAA is how it starts", Decrypt( result.NewText ) );
        }

        [TestMethod]
        public void SeveralKinds_KeepTheFormat()
        {
            Assert.AreEqual( "secret", Decrypt( ConvertOne( Encrypt( "secret", _current ), _either ) ) );

            var converted = ConvertOne( EncryptForPurpose( "secret", Purpose ), _either );

            Assert.IsTrue( PurposeEncryption.TryDecrypt( converted, _new, Purpose, out var plain, out _ ) );
            Assert.AreEqual( "secret", Encoding.UTF8.GetString( plain ) );
        }

        [TestMethod]
        public void PurposeSpecificValue_ConvertsFromAnOldKey()
        {
            var converted = ConvertOne( EncryptForPurpose( "secret", Purpose, key: _old ), _either );

            Assert.IsTrue( PurposeEncryption.TryDecrypt( converted, _new, Purpose, out var plain, out _ ) );
            Assert.AreEqual( "secret", Encoding.UTF8.GetString( plain ) );
        }

        [TestMethod]
        public void ValueForAnotherPurpose_IsUndecryptable()
        {
            Assert.AreEqual( ProblemReason.Undecryptable, Convert( EncryptForPurpose( "secret", "Another.Purpose" ), _either ).Problem );
        }

        [TestMethod]
        public void IdKeyList_KeepsSpacingAndEmptyEntries()
        {
            var text = $" {_current.GetIdKey( 14 )} ,,{_current.GetIdKey( 15 )}";

            Assert.AreEqual( $" {_new.GetIdKey( 14 )} ,,{_new.GetIdKey( 15 )}", ConvertOne( text, _groupTypes ) );
        }

        [TestMethod]
        public void BadIdKeys_AreReported()
        {
            Assert.AreEqual( ProblemReason.BadIdKey, Convert( "14", _groupTypes ).Problem );
            Assert.AreEqual( ProblemReason.BadIdKey, Convert( _current.GetIdKey( 9999 ), _groupTypes ).Problem, "The Id doesn't exist." );
            Assert.AreEqual( ProblemReason.BadIdKey, Convert( _old.GetIdKey( 14 ), _groupTypes ).Problem, "Rock never uses old keys for IdKeys." );
            Assert.AreEqual( ProblemReason.BadIdKey, Convert( $"{_current.GetIdKey( 14 )},14", _groupTypes ).Problem, "One bad entry fails the row." );
        }

        [TestMethod]
        public void Json_ChangesOnlyTheListedValues()
        {
            var secret = Encrypt( "secret", _current );
            var shape = Shape.Json( new JsonPath( "People[].Secret", Encrypted.Normal ) );
            var format = "{ \"Secret\" : \"{0}\",\r\n\t\"People\":[ {\"secret\":\"{1}\", \"Age\": 1.50e+2, \"Other\":\"{0}\", \"Note\":\"\\u00e9 \\\"\\/\\\\\"},{\"Secret\":null},{\"Secret\":\"\"}, {\"Secret\":\"plain\"} ],\"Unknown\":[[],{},true] }\n";
            var text = format.Replace( "{0}", secret ).Replace( "{1}", secret.Replace( "+", "\\u002B" ).Replace( "/", "\\/" ) );

            var newText = ConvertOne( text, shape );
            var newSecret = ( string ) JObject.Parse( newText )["People"][0]["secret"];

            Assert.AreEqual( "secret", Decrypt( newSecret ) );
            Assert.AreEqual( format.Replace( "{0}", secret ).Replace( "{1}", newSecret ), newText );
        }

        [TestMethod]
        public void JsonThatIsAnArray_ChangesEveryEntry()
        {
            var shape = Shape.Json( new JsonPath( "[]", new IdKeyKind( "GroupType" ) ) );
            var text = $"[\"{_current.GetIdKey( 14 )}\", \"{_current.GetIdKey( 15 )}\"]";

            Assert.AreEqual( $"[\"{_new.GetIdKey( 14 )}\", \"{_new.GetIdKey( 15 )}\"]", ConvertOne( text, shape ) );
            Assert.AreEqual( RowOutcome.PlainText, Convert( "[]", shape ).Outcome );
        }

        [TestMethod]
        public void JsonInsideJson_ChangesOnlyTheInnerValue()
        {
            var shape = Shape.Json( new JsonPath( "FieldValues.* > key", Encrypted.ForPurpose( Purpose ) ) );
            var encrypted = EncryptForPurpose( "secret", Purpose );
            var format = "{\"FieldValues\":{\"a.b\":\"{\\\"other\\\":\\\"tab\\\\t \\\\\\\"quoted\\\\\\\" \\u00e9\\\", \\u0022key\\u0022 : \\\"{0}\\\"}\",\"c\":\"just {text\",\"d\":5}}";

            var newText = ConvertOne( format.Replace( "{0}", encrypted.Replace( "+", "\\u002B" ).Replace( "=", "\\\\u003d" ) ), shape );
            var newValue = ( string ) JObject.Parse( ( string ) JObject.Parse( newText )["FieldValues"]["a.b"] )["key"];

            Assert.IsTrue( PurposeEncryption.TryDecrypt( newValue, _new, Purpose, out var plain, out _ ) );
            Assert.AreEqual( "secret", Encoding.UTF8.GetString( plain ) );
            Assert.AreEqual( format.Replace( "{0}", newValue ), newText );
        }

        [TestMethod]
        [DataRow( "" )]
        [DataRow( "{\"A\":\"x\"" )]
        [DataRow( "{\"A\":\"x\"} extra" )]
        [DataRow( "{\"A\":\"x\",}" )]
        [DataRow( "{\"A\":\"\\q\"}" )]
        [DataRow( "{\"A\":\"\\u12\"}" )]
        [DataRow( "{\"A\":01}" )]
        [DataRow( "{\"A\":nul}" )]
        [DataRow( "{A:1}" )]
        [DataRow( "{\"A\":\"{\\\"key\\\":\"}" )]
        public void DamagedJson_IsReported( string text )
        {
            Assert.AreEqual( ProblemReason.BadJson, Convert( text, Shape.Json( new JsonPath( "A > key", Encrypted.Normal ) ) ).Problem );
        }

        [TestMethod]
        public void VeryDeepJson_IsReportedInsteadOfCrashing()
        {
            var text = new string( '[', 100000 );

            Assert.AreEqual( ProblemReason.BadJson, Convert( text, Shape.Json( new JsonPath( "A", Encrypted.Normal ) ) ).Problem );
        }

        [TestMethod]
        public void ResultThatDoesNotFit_IsReported()
        {
            var text = Encrypt( "secret", _current );

            Assert.AreEqual( RowOutcome.Converted, Convert( text, _normal, text.Length ).Outcome );
            Assert.AreEqual( ProblemReason.TooLong, Convert( text, _normal, text.Length - 1 ).Problem );
        }

        private static string Encrypt( string text, RockKey key, EncryptionFormat format = EncryptionFormat.V1 ) => NormalEncryption.Encrypt( Encoding.UTF8.GetBytes( text ), key, format );

        private static string EncryptForPurpose( string text, string purpose, EncryptionFormat format = EncryptionFormat.V1, RockKey key = null ) => PurposeEncryption.Encrypt( Encoding.UTF8.GetBytes( text ), key ?? _current, purpose, format );

        private static string Decrypt( string encrypted )
        {
            Assert.IsTrue( NormalEncryption.TryDecrypt( encrypted, _new, out var plain, out _ ), "The new key doesn't decrypt it." );

            return Encoding.UTF8.GetString( plain );
        }

        private static string ConvertOne( string text, Shape shape )
        {
            var result = Convert( text, shape );

            Assert.AreEqual( RowOutcome.Converted, result.Outcome, $"Problem: {result.Problem}" );

            return result.NewText;
        }

        private static RowResult Convert( string text, Shape shape, int? maximumLength = null )
        {
            var ids = new[] { 14, 15 };

            return RowConverter.Convert( text, shape, maximumLength, new ConversionContext( new[] { _current, _old }, _new, ( table, id ) => ( table == "GroupType" || table == "PersonAlias" ) && ids.Contains( id ) ) );
        }
    }
}
