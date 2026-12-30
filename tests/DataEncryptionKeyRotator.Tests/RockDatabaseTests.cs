using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using System.Text.RegularExpressions;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Running;
using DataEncryptionKeyRotator.Scanning;
using DataEncryptionKeyRotator.Site;

using Microsoft.VisualStudio.TestTools.UnitTesting;

using Newtonsoft.Json.Linq;

namespace DataEncryptionKeyRotator.Tests
{
    /// <summary>
    /// Compares the scan and conversion of a test database in <c>test-data</c> with its manifest. Only reads.
    /// </summary>
    /// <remarks>
    /// Runs only when <c>KEY_ROTATOR_TEST_ROCK</c> is the website folder that uses one of those databases.
    /// </remarks>
    [TestClass]
    [TestCategory( "RockDatabase" )]
    public class RockDatabaseTests
    {
        private static readonly string _folder = Environment.GetEnvironmentVariable( "KEY_ROTATOR_TEST_ROCK" );

        [TestInitialize]
        public void Initialize()
        {
            if ( string.IsNullOrEmpty( _folder ) )
            {
                Assert.Inconclusive( "KEY_ROTATOR_TEST_ROCK isn't set." );
            }

            using ( var database = new RunDatabase( RockSite.Load( _folder ).ConnectionString ) )
            {
                if ( new ProgressStore( database ).FindRun() != null )
                {
                    Assert.Inconclusive( "This database has been rotated. Restore its backup and web.config to run these tests." );
                }
            }
        }

        [TestMethod]
        public void Scan_FindsEverythingInTheManifest()
        {
            var path = Path.Combine( Path.GetTempPath(), $"{Guid.NewGuid():N}.json" );

            try
            {
                using ( var answers = new StringReader( "convert\nconvert\nignore\n" ) )
                {
                    Assert.AreEqual( 0, new ScanCommand( answers, TextWriter.Null ).Run( new ScanOptions { RockFolder = _folder, RunFilePath = path } ) );
                }

                var runFile = RunFile.Load( path );
                var plugin = "_com_example_KeyRotation_";

                CollectionAssert.AreEqual(
                    new[] { (plugin + "Kiosk.ApiToken", LocationAction.Convert, 2L), (plugin + "Kiosk.ApiTokenAnsi", LocationAction.Convert, 1L), (plugin + "SyncLog.Payload", LocationAction.Ignore, 2L) },
                    runFile.Locations.Where( l => l.Unknown != null ).Select( l => (l.Name, l.Action, l.ExpectedCount) ).ToArray() );

                CollectionAssert.AreEquivalent(
                    new[] { (plugin + "CompositeKey.Secret", 2L), (plugin + "GuidKey.Secret", 1L), (plugin + "NoKey.Secret", 1L), (plugin + "Note.Body", 2L), (plugin + "Purpose.Token", 1L), ("DefinedType.HelpText", 1L) },
                    runFile.ManualWork.Select( m => (m.Name, m.Count) ).ToArray() );

                var expected = GetKnownRowsInManifest().ToList();
                var actual = GetKnownRowsInDatabase().ToList();

                Assert.AreEqual( string.Empty, string.Join( ", ", expected.Except( actual ) ), "In the manifest, but not found." );

                // History of two plain-text values. The manifest lists the values, but only lists history that is encrypted.
                expected.Add( "AttributeValueHistorical.Value 44" );
                expected.Add( "AttributeValueHistorical.Value 45" );

                Assert.AreEqual( string.Empty, string.Join( ", ", actual.Except( expected ) ), "Found, but not in the manifest." );
                Assert.AreEqual( expected.Count, actual.Count );
            }
            finally
            {
                File.Delete( path );
            }
        }

        [TestMethod]
        public void Conversion_MatchesEveryItemInTheManifest()
        {
            var newKey = new RockKey( "a made-up new key" );
            var rows = new Dictionary<string, ConvertedRow>();
            var site = RockSite.Load( _folder );
            var profile = Profile.For( site.Version );

            using ( var database = new RunDatabase( site.ConnectionString ) )
            {
                var converter = new LocationConverter( database, site.Keys, newKey );
                var kiosk = new[] { "ApiToken", "ApiTokenAnsi" }.Select( c => RowSource.ForUnknown( new UnknownColumn { Schema = "dbo", Table = "_com_example_KeyRotation_Kiosk", Column = c }, "Id", profile.Locations ) );

                foreach ( var source in profile.Locations.Select( RowSource.ForKnown ).Concat( kiosk ) )
                {
                    foreach ( var row in converter.Convert( source ).SelectMany( b => b ) )
                    {
                        rows.Add( $"{source.Table}.{source.Column} {row.Id}", row );
                    }
                }
            }

            var checkedCount = 0;

            foreach ( var item in LoadManifest() )
            {
                var name = ( string ) item["name"];
                var action = ( string ) item["action"];

                if ( !rows.TryGetValue( GetRowName( item ), out var row ) )
                {
                    // Empty values, other tables, and unknown data the tool can't convert.
                    Assert.AreNotEqual( "convert", action, name );
                    continue;
                }

                checkedCount++;

                switch ( action )
                {
                    case "convert":
                        Assert.AreEqual( RowOutcome.Converted, row.Result.Outcome, name );
                        AssertConverted( item, row, newKey );
                        break;
                    case "leaveAlone":
                        Assert.AreEqual( RowOutcome.PlainText, row.Result.Outcome, name );
                        break;
                    default:
                        Assert.AreEqual( GetExpectedProblem( item ), row.Result.Problem, name );
                        break;
                }
            }

            Assert.AreEqual( _expectedCounts[Release], checkedCount );
        }

        private static ProblemReason GetExpectedProblem( JToken item )
        {
            var reason = ( string ) item["expectedReason"];

            return reason.Contains( "JSON" ) ? ProblemReason.BadJson : reason.Contains( "IdKey" ) ? ProblemReason.BadIdKey : ProblemReason.Undecryptable;
        }

        /// <summary>
        /// Reads the value from the new text with Json.NET, not the tool's own reader, and compares it with the manifest.
        /// </summary>
        private static void AssertConverted( JToken item, ConvertedRow row, RockKey newKey )
        {
            var name = ( string ) item["name"];
            var path = ( string ) item["path"];
            var token = ( JToken ) row.Result.NewText;

            if ( path == "mentions" )
            {
                var idKey = new Regex( "(?<=data-identifier=\")[^\"]*" );

                Assert.AreEqual( idKey.Replace( row.OldText, "" ), idKey.Replace( row.Result.NewText, "" ), name );
                token = new JArray( idKey.Matches( row.Result.NewText ).Cast<Match>().Select( m => m.Value ) );
                path = null;
            }

            foreach ( var part in string.IsNullOrEmpty( path ) ? Array.Empty<string>() : path.Split( new[] { " > " }, StringSplitOptions.None ) )
            {
                // A field's Guid needs quoting in a JSONPath.
                token = JToken.Parse( ( string ) token ).SelectToken( Regex.Replace( part.Replace( "[]", string.Empty ), @"FieldValues\.(.+)$", "FieldValues['$1']" ), true );
            }

            if ( ( ( string ) item["format"] ).StartsWith( "idkey" ) )
            {
                var idKeys = token is JArray array ? array.Select( t => ( string ) t ) : ( ( string ) token ).Split( ',' );
                var ids = idKeys.Select( k => newKey.TryGetId( k, out var id ) ? id : -1 ).ToArray();

                CollectionAssert.AreEqual( item["expectedIds"].Select( i => ( int ) i ).ToArray(), ids, name );
                return;
            }

            var purpose = ( string ) item["purpose"];
            byte[] plain;
            EncryptionFormat format;

            Assert.IsTrue( purpose == null ? NormalEncryption.TryDecrypt( ( string ) token, newKey, out plain, out format ) : PurposeEncryption.TryDecrypt( ( string ) token, newKey, purpose, out plain, out format ), name );
            Assert.AreEqual( name.StartsWith( "v2/" ) ? EncryptionFormat.V2 : EncryptionFormat.V1, format, name );

            for ( var layer = ( int? ) item["layers"] ?? 1; layer > 1; layer-- )
            {
                Assert.IsTrue( NormalEncryption.TryDecrypt( Encoding.UTF8.GetString( plain ), newKey, out plain, out _ ), name );
            }

            using ( var sha = SHA256.Create() )
            {
                Assert.AreEqual( ( string ) item["expectedSha256"], BitConverter.ToString( sha.ComputeHash( plain ) ).Replace( "-", string.Empty ).ToLowerInvariant(), name );
            }
        }

        /// <remarks>
        /// v17 has 143 to convert, 19 problems and 6 rows of plain text. A newer release replaces some of those and adds its own, such as 2 and 28 for 18.1.0.
        /// </remarks>
        private static readonly Dictionary<string, int> _expectedCounts = new Dictionary<string, int>
        {
            ["17.14.1"] = 168,
            ["18.1.0"] = 168 - 2 + 28,
            ["18.2.4"] = 168 - 2 + 28,
            ["18.3.5"] = 168 - 2 + 29,
            ["18.10.1"] = 168 - 3 + 32,
            ["19.1.8"] = 168 - 2 + 30,
            ["19.11.0"] = 168 - 3 + 36
        };

        private static string Release => RockSite.Load( _folder ).Version;

        /// <remarks>
        /// Each v18 and v19 database is an upgraded copy of the v17 one. A newer item replaces every v17 item for the same row.
        /// </remarks>
        private static IReadOnlyList<JToken> LoadManifest()
        {
            var v17 = LoadItems( "v17" );

            if ( Release.StartsWith( "17." ) )
            {
                return v17;
            }

            var newer = LoadItems( Path.Combine( "v" + Release.Split( '.' )[0], Release ) );
            var replaced = new HashSet<string>( newer.Select( GetRowName ) );

            return v17.Where( i => !replaced.Contains( GetRowName( i ) ) ).Concat( newer ).ToList();
        }

        private static IReadOnlyList<JToken> LoadItems( string folder )
        {
            return JObject.Parse( File.ReadAllText( Path.Combine( AppDomain.CurrentDomain.BaseDirectory, "test-data", folder, "manifest.json" ) ) )["items"].ToList();
        }

        private static string GetRowName( JToken item ) => $"{item["table"]}.{item["column"]} {item["rowId"]}";

        /// <summary>
        /// Every row the manifest expects in a known location, except empty ones, which scan doesn't count.
        /// </summary>
        private static IEnumerable<string> GetKnownRowsInManifest()
        {
            var tables = Profile.For( RockSite.Load( _folder ).Version ).Locations.Select( l => l.Table ).ToList();

            return LoadManifest()
                .Where( i => tables.Contains( ( string ) i["table"] ) && ( string ) i["column"] != "ValueFormatted" && ( string ) i["column"] != "Key" )
                .Where( i => ( string ) i["format"] != "null" && ( string ) i["format"] != "empty" )
                .Where( i => !( ( string ) i["name"] ).StartsWith( "idKeyHistory/" ) )
                .Select( GetRowName )
                .Distinct();
        }

        private static IEnumerable<string> GetKnownRowsInDatabase()
        {
            var site = RockSite.Load( _folder );

            using ( var connection = new SqlConnection( site.ConnectionString ) )
            {
                connection.Open();

                foreach ( var location in Profile.For( site.Version ).Locations )
                {
                    using ( var command = new SqlCommand( $"SELECT t.[Id] FROM [{location.Table}] t WHERE t.[{location.Column}] <> '' AND {location.Rows ?? "1 = 1"}", connection ) )
                    using ( var reader = command.ExecuteReader() )
                    {
                        while ( reader.Read() )
                        {
                            yield return $"{location.Table}.{location.Column} {reader.GetInt32( 0 )}";
                        }
                    }
                }
            }
        }
    }
}
