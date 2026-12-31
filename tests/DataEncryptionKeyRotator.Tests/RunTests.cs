using System;
using System.Collections.Generic;
using System.Data.SqlClient;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Text;
using System.Threading;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Running;
using DataEncryptionKeyRotator.Scanning;
using DataEncryptionKeyRotator.Site;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    [TestCategory( "Docker" )]
    public class RunTests
    {
        // Rock stopped, backed up, update web.config.
        private static readonly string[] _allYes = { "yes", "yes", "yes" };

        // Rock stopped, update web.config.
        private static readonly string[] _resumeYes = { "yes", "yes" };

        private static readonly RockKey _current = new RockKey( TestSite.CurrentKeyText );

        private TestSite _site;

        private string _work;

        private string _output;

        [TestInitialize]
        public void Initialize()
        {
            _site = new TestSite();
            _work = Directory.CreateDirectory( _site.Folder + "_work" ).FullName;
        }

        [TestCleanup]
        public void Cleanup()
        {
            _site?.Dispose();

            if ( _work != null )
            {
                Directory.Delete( _work, true );
            }
        }

        [TestMethod]
        public void Run_ConvertsEverythingAndUpdatesWebConfig()
        {
            AddKioskSetting( _current.GetIdKey( 7 ), _current.GetIdKey( 99 ) );
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 ), ( @1 ), ( 'plain' ), ( 'EAAAAdamaged' ), ( '' ), ( NULL )", TestSite.Encrypt( "é current" ), TestSite.Encrypt( "old", TestSite.OldKeyText ) );
            _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [Key], [EntityTypeQualifierColumn], [DefaultValue] ) VALUES ( 50, 1, 'core_ChatConfiguration', 'SystemSetting', @0 ), ( 51, 1, 'Other', '', 'x' )", $"{{ \"ApiKey\": \"\", \"ApiSecret\": \"{TestSite.Encrypt( "chat" )}\" }}" );
            _site.Execute( "CREATE TABLE [Plugin] ( [Key] BIGINT PRIMARY KEY, [Secret] VARCHAR(200), [Legacy] NTEXT, [Ansi] TEXT, [Log] VARCHAR(200) )" );
            _site.Execute( "INSERT INTO [Plugin] VALUES ( -5, @0, @0, @0, @0 )", TestSite.Encrypt( "plugin" ) );
            Scan( "convert", "convert", "convert", "ignore" );
            var originalConfig = File.ReadAllBytes( ConfigPath );
            var log = _site.GetValue<string>( "SELECT [Log] FROM [Plugin]" );

            Assert.AreEqual( 0, Run( _allYes ), _output );
            StringAssert.Contains( _output, "Don't delete or move this file" );
            StringAssert.Contains( _output, "Keep a secure backup of web.config" );

            var newKey = GetNewKey();

            Assert.AreEqual( "é current", Decrypt( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument] WHERE [Id] = 1", newKey ) );
            Assert.AreEqual( "old", Decrypt( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument] WHERE [Id] = 2", newKey ) );
            Assert.AreEqual( "plain,EAAAAdamaged", _site.GetValue<string>( "SELECT STRING_AGG( [SignatureDataEncrypted], ',' ) WITHIN GROUP ( ORDER BY [Id] ) FROM [SignatureDocument] WHERE [Id] IN ( 3, 4 )" ) );
            Assert.AreEqual( "chat", Decrypt( "SELECT JSON_VALUE( [DefaultValue], '$.ApiSecret' ) FROM [Attribute] WHERE [Id] = 50", newKey ) );

            foreach ( var column in new[] { "Secret", "Legacy", "Ansi" } )
            {
                Assert.AreEqual( "plugin", Decrypt( $"SELECT CAST( [{column}] AS NVARCHAR(MAX) ) FROM [Plugin]", newKey ) );
            }

            Assert.AreEqual( log, _site.GetValue<string>( "SELECT [Log] FROM [Plugin]" ), "Ignored data isn't changed." );
            Assert.AreEqual( newKey.GetIdKey( 7 ), _site.GetValue<string>( "SELECT [Value] FROM [AttributeValue] WHERE [Id] = 1" ) );
            Assert.AreEqual( _current.GetIdKey( 99 ), _site.GetValue<string>( "SELECT [Value] FROM [AttributeValue] WHERE [Id] = 2" ), "There is no device 99." );
            Assert.AreEqual( "1:1,2:0", _site.GetValue<string>( "SELECT STRING_AGG( CONCAT( [Id], ':', [IsPersistedValueDirty] ), ',' ) WITHIN GROUP ( ORDER BY [Id] ) FROM [AttributeValue]" ) );
            Assert.AreEqual( "30:0,50:1,51:0", _site.GetValue<string>( "SELECT STRING_AGG( CONCAT( [Id], ':', [IsDefaultPersistedValueDirty] ), ',' ) WITHIN GROUP ( ORDER BY [Id] ) FROM [Attribute]" ) );

            var keys = RockSite.Load( _site.Folder ).Keys;

            Assert.AreEqual( newKey.Fingerprint, keys.Single().Fingerprint, "Old keys are removed." );
            CollectionAssert.AreEqual( originalConfig, File.ReadAllBytes( Directory.GetFiles( _work, "web.config.*.backup" ).Single() ) );
            Assert.AreEqual( "Complete", _site.GetValue<string>( "SELECT [State] FROM [_KeyRotationRun]" ) );

            var words = _output + File.ReadAllText( GetPath( "run.run.log" ) );

            StringAssert.Contains( words, "SignatureDocument.SignatureDataEncrypted, row 4: Undecryptable" );
            Assert.IsFalse( words.Contains( "EAAAA" ) || words.Contains( "made-up" ) || words.Contains( KeyFile.Load( GetPath( "key.json" ) ).DataEncryptionKey ), "No keys or values." );

            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _allYes ) ).Message, "already finished" );
        }

        [TestMethod]
        public void Run_WorksOnRock17_13()
        {
            _site.Dispose();
            _site = new TestSite( "17.13.0" );
            AddKioskSetting( _current.GetIdKey( 7 ) );
            AddSignatures( 1 );

            // Rock 17.13 leaves some settings as plain text that 17.14 encrypts.
            _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [Key], [EntityTypeQualifierColumn], [DefaultValue] ) VALUES ( 50, 1, 'core_ObservabilityEndpointHeaders', 'SystemSetting', 'token=plain' )" );
            Scan();

            Assert.AreEqual( 0, Run( _allYes ), _output );

            var newKey = GetNewKey();

            Assert.AreEqual( "17.13.0", _site.GetValue<string>( "SELECT [RockVersion] FROM [_KeyRotationRun]" ) );
            Assert.AreEqual( "signature", Decrypt( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument]", newKey ) );
            Assert.AreEqual( newKey.GetIdKey( 7 ), _site.GetValue<string>( "SELECT [Value] FROM [AttributeValue]" ) );
            Assert.AreEqual( "token=plain", _site.GetValue<string>( "SELECT [DefaultValue] FROM [Attribute] WHERE [Id] = 50" ) );
        }

        [TestMethod]
        [DataRow( "17.13.0" )]
        [DataRow( "17.14.1" )]
        [DataRow( "19.1.8" )]
        [DataRow( "19.11.0" )]
        public void Run_ConvertsMentionsAndNothingElseInTheNote( string rockVersion )
        {
            _site.Dispose();
            _site = new TestSite( rockVersion );

            if ( rockVersion.StartsWith( "19." ) )
            {
                AddRock19Tables();
            }

            const string Unknown = "1", Unstructured = "2", Structured = "3";
            var note = " Hi <span class=\"mention\" data-identifier=\"{0}\">@Zoë 😀</span>,\r\n\n<div>1 &lt; 2 &amp; 3&nbsp;</div>\t<br>{0} ";
            var old = _current.GetIdKey( 21 );

            _site.Execute( $"INSERT INTO [PersonAlias] VALUES ( 21 ); INSERT INTO [NoteType] VALUES ( {Unknown}, 0 ), ( {Unstructured}, 1 ), ( {Structured}, 2 )" );
            _site.Execute( $"INSERT INTO [Note] VALUES ( {Unknown}, @0 ), ( {Structured}, @0 ), ( {Unstructured}, @0 ), ( {Unknown}, 'no mention' ), ( {Unknown}, NULL ), ( {Unknown}, @1 )", string.Format( note, old ), string.Format( note, _current.GetIdKey( 99 ) ) );
            Scan();

            Assert.AreEqual( 0, Run( _allYes ), _output );

            var converted = note.Replace( "\"{0}\"", $"\"{GetNewKey().GetIdKey( 21 )}\"" ).Replace( "{0}", old );

            Assert.AreEqual( converted, _site.GetValue<string>( "SELECT [Text] FROM [Note] WHERE [Id] = 1" ) );
            Assert.AreEqual( converted, _site.GetValue<string>( "SELECT [Text] FROM [Note] WHERE [Id] = 2" ) );
            Assert.AreEqual( string.Format( note, old ), _site.GetValue<string>( "SELECT [Text] FROM [Note] WHERE [Id] = 3" ), "Rock doesn't look for mentions in unstructured notes." );
            Assert.AreEqual( "no mention", _site.GetValue<string>( "SELECT [Text] FROM [Note] WHERE [Id] = 4" ) );
            Assert.AreEqual( string.Format( note, _current.GetIdKey( 99 ) ), _site.GetValue<string>( "SELECT [Text] FROM [Note] WHERE [Id] = 6" ), "There is no alias 99." );
            Assert.AreEqual( 0, _site.GetValue<int>( "SELECT COUNT(*) FROM [_KeyRotationProblem]" ) );
        }

        [TestMethod]
        public void Run_ConvertsWhatRock18Added()
        {
            _site.Dispose();
            _site = new TestSite( "18.10.1" );
            AddRock19Tables();
            _site.Execute( @"
INSERT INTO [EntityType] VALUES ( 4, 'Rock.Model.Group' );
INSERT INTO [BlockType] VALUES ( 3, '2E4292B9-CD68-41E9-86BD-356ACCD54F36' );
INSERT INTO [Block] VALUES ( 30, 3 );
INSERT INTO [Person] VALUES ( 11 );
INSERT INTO [Group] VALUES ( 12 );" );
            _site.Execute( "INSERT INTO [AIAgentSessionAnchor] VALUES ( 1, @0 ), ( 4, @1 )", $"{{\"EntityKey\":\"{_current.GetIdKey( 11 )}\"}}", $"{{\"EntityKey\":\"{_current.GetIdKey( 12 )}\"}}" );
            _site.Execute( "INSERT INTO [PersonPreference] VALUES ( 'block-30-message-filter-component', @0 )", $"[\"{_current.GetIdKey( 1 )}\",\"{_current.GetIdKey( 4 )}\"]" );
            Scan();

            Assert.AreEqual( 0, Run( _allYes ), _output );

            var newKey = GetNewKey();

            Assert.AreEqual( newKey.GetIdKey( 11 ), _site.GetValue<string>( "SELECT JSON_VALUE( [PayloadJson], '$.EntityKey' ) FROM [AIAgentSessionAnchor] WHERE [Id] = 1" ) );
            Assert.AreEqual( newKey.GetIdKey( 12 ), _site.GetValue<string>( "SELECT JSON_VALUE( [PayloadJson], '$.EntityKey' ) FROM [AIAgentSessionAnchor] WHERE [Id] = 2" ) );
            Assert.AreEqual( $"[\"{newKey.GetIdKey( 1 )}\",\"{newKey.GetIdKey( 4 )}\"]", _site.GetValue<string>( "SELECT [Value] FROM [PersonPreference]" ) );
        }

        [TestMethod]
        public void Run_ConvertsWhatRock19Added()
        {
            _site.Dispose();
            _site = new TestSite( "19.11.0" );
            AddRock19Tables();
            _site.Execute( @"
INSERT INTO [EntityType] VALUES ( 4, 'Rock.Model.Group' );
INSERT INTO [BlockType] VALUES ( 2, 'D87B84DC-7AD9-42A2-B18D-88B7E71DADA8' ), ( 3, '2E4292B9-CD68-41E9-86BD-356ACCD54F36' );
INSERT INTO [Block] VALUES ( 20, 2 ), ( 30, 3 ), ( 40, 1 );
INSERT INTO [Person] VALUES ( 11 );
INSERT INTO [Group] VALUES ( 12 );
INSERT INTO [NoteType] VALUES ( 13, 0 );" );
            _site.Execute( "INSERT INTO [AIAgentSessionAnchor] VALUES ( 1, @0 ), ( 4, @1 ), ( 4, '' )", $"{{\"EntityKey\":\"{_current.GetIdKey( 11 )}\"}}", $"{{\"EntityKey\":\"{_current.GetIdKey( 12 )}\"}}" );
            _site.Execute(
                "INSERT INTO [PersonPreference] VALUES ( 'block-20-selected-note-type', @0 ), ( 'block-20-selected-note-type', '' ), ( 'block-30-message-filter-component', @1 ), ( 'block-40-selected-note-type', @0 )",
                _current.GetIdKey( 13 ),
                $"[\"{_current.GetIdKey( 1 )}\",\"{_current.GetIdKey( 4 )}\"]" );

            var settings = new[] { "core_ConnectedServicesAuth", "core_ConnectedServicesManifestEncrypted", "core_ConnectedServicesConfigurationEncrypted" };

            for ( var i = 0; i < settings.Length; i++ )
            {
                _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [Key], [EntityTypeQualifierColumn], [DefaultValue] ) VALUES ( @0, 1, @1, 'SystemSetting', @2 )", 50 + i, settings[i], TestSite.Encrypt( settings[i], format: EncryptionFormat.V2 ) );
            }

            _site.Execute( "INSERT INTO [Attribute] ( [Id], [Guid], [FieldTypeId], [Key] ) VALUES ( 60, 'B2CAB2A1-BFFD-ADB4-4DEC-7D762BC2793F', 1, 'GoogleApiKeyServer' ); INSERT INTO [AttributeValue] ( [AttributeId], [Value] ) VALUES ( 60, @0 )", TestSite.Encrypt( "google", format: EncryptionFormat.V2 ) );
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 ), ( @1 )", TestSite.Encrypt( "from 17" ), TestSite.Encrypt( "from 19", format: EncryptionFormat.V2 ) );
            Scan();

            Assert.AreEqual( 0, Run( _allYes ), _output );

            var newKey = GetNewKey();

            Assert.AreEqual( newKey.GetIdKey( 11 ), _site.GetValue<string>( "SELECT JSON_VALUE( [PayloadJson], '$.EntityKey' ) FROM [AIAgentSessionAnchor] WHERE [Id] = 1" ) );
            Assert.AreEqual( newKey.GetIdKey( 12 ), _site.GetValue<string>( "SELECT JSON_VALUE( [PayloadJson], '$.EntityKey' ) FROM [AIAgentSessionAnchor] WHERE [Id] = 2" ) );
            Assert.AreEqual( newKey.GetIdKey( 13 ), _site.GetValue<string>( "SELECT [Value] FROM [PersonPreference] WHERE [Id] = 1" ) );
            Assert.AreEqual( $"[\"{newKey.GetIdKey( 1 )}\",\"{newKey.GetIdKey( 4 )}\"]", _site.GetValue<string>( "SELECT [Value] FROM [PersonPreference] WHERE [Id] = 3" ) );
            Assert.AreEqual( _current.GetIdKey( 13 ), _site.GetValue<string>( "SELECT [Value] FROM [PersonPreference] WHERE [Id] = 4" ), "Another type of block." );
            Assert.AreEqual( "google", Decrypt( "SELECT [Value] FROM [AttributeValue] WHERE [AttributeId] = 60", newKey ) );
            Assert.AreEqual( "from 17", Decrypt( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument] WHERE [Id] = 1", newKey ) );
            Assert.AreEqual( "from 19", Decrypt( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument] WHERE [Id] = 2", newKey ) );

            for ( var i = 0; i < settings.Length; i++ )
            {
                Assert.AreEqual( settings[i], Decrypt( $"SELECT [DefaultValue] FROM [Attribute] WHERE [Id] = {50 + i}", newKey ) );
            }
        }

        [TestMethod]
        public void KilledPartway_StillEndsWithCorrectData()
        {
            const int RowCount = 4000;

            AddKioskSetting( Enumerable.Repeat( _current.GetIdKey( 7 ), 1 ).ToArray() );
            _site.Execute( "INSERT INTO [AttributeValue] ( [AttributeId], [Value] ) SELECT TOP ( @0 ) 30, @1 FROM sys.all_columns", RowCount - 1, _current.GetIdKey( 7 ) );
            _site.Execute( "INSERT INTO [SignatureDocument] SELECT TOP ( @0 ) CASE WHEN ROW_NUMBER() OVER ( ORDER BY ( SELECT 1 ) ) % 2 = 0 THEN @1 ELSE @2 END FROM sys.all_columns", RowCount, TestSite.Encrypt( "current" ), TestSite.Encrypt( "old", TestSite.OldKeyText ) );
            Scan();

            var random = new Random( 1 );

            for ( var i = 0; i < 5; i++ )
            {
                Assert.IsNull( RunProcess( ": rows ", random.Next( 1, 3 ), random.Next( 100 ) ), _output );

                var converted = GetConvertedCount();

                Assert.IsTrue( converted > 0 && converted < 2 * RowCount, $"Kill {i + 1} landed after {converted} rows." );
            }

            for ( var i = 0; i < 3; i++ )
            {
                Assert.IsNull( RunProcess( "Reading everything again", 1, random.Next( 300 ) ), _output );
            }

            Assert.AreEqual( 0, RunProcess(), _output );

            var newKey = GetNewKey();

            Assert.AreEqual( RowCount, _site.GetValue<int>( $"SELECT COUNT( * ) FROM [AttributeValue] WHERE [Value] = '{newKey.GetIdKey( 7 )}' COLLATE Latin1_General_BIN2 AND [IsPersistedValueDirty] = 1" ) );

            var texts = ReadAll( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument] ORDER BY [Id]" ).Select( v => DecryptValue( v, newKey ) ).ToList();

            CollectionAssert.AreEqual( Enumerable.Range( 1, RowCount ).Select( i => i % 2 == 0 ? "current" : "old" ).ToList(), texts );
        }

        [TestMethod]
        public void StoppingBetweenBatches_ContinuesLater()
        {
            AddSignatures( 5 );
            Scan();

            using ( var stop = new CancellationTokenSource() )
            {
                stop.Cancel();
                Assert.AreEqual( 1, Run( _allYes, stop.Token, 2 ) );
            }

            Assert.AreEqual( 2L, GetConvertedCount() );
            StringAssert.Contains( _output, "KEEP ROCK OFFLINE" );
            Assert.AreEqual( 2, RockSite.Load( _site.Folder ).Keys.Count, "web.config isn't changed." );

            Assert.AreEqual( 0, Run( _resumeYes ), _output );
            Assert.AreEqual( 5L, GetConvertedCount() );
            StringAssert.Contains( _output, "Continuing the run" );
            Assert.IsFalse( _output.Contains( "backed up" ), "The backup question is only for a new run." );
        }

        [TestMethod]
        public void AnyAnswerExceptYes_ChangesNothing()
        {
            AddSignatures( 1 );
            Scan();

            for ( var i = 0; i < 2; i++ )
            {
                Assert.AreEqual( 1, Run( _allYes.Take( i ).Concat( new[] { "y" } ).ToArray() ) );
                StringAssert.Contains( _output, "No Rock data was changed" );
                Assert.AreEqual( 0, _site.GetValue<int>( "SELECT COUNT( * ) FROM sys.tables WHERE [name] LIKE '[_]KeyRotation%'" ) );
            }

            Assert.AreEqual( 1, Run( "yes", "yes", "no" ) );
            Assert.AreEqual( 2, RockSite.Load( _site.Folder ).Keys.Count, "web.config isn't changed." );
            Assert.AreEqual( 0, Run( _resumeYes ), _output );
        }

        [TestMethod]
        public void KeyFileLeftByAnUnstartedRun_IsUsedAgain()
        {
            AddSignatures( 1 );
            Scan();
            var keyText = KeyFile.Create( GetPath( "key.json" ), RunFile.Load( GetPath( "run.json" ) ).Database ).DataEncryptionKey;

            Assert.AreEqual( 0, Run( _allYes ), _output );

            StringAssert.Contains( _output, "Using the new key already in" );
            Assert.AreEqual( new RockKey( keyText ).Fingerprint, RockSite.Load( _site.Folder ).Keys.Single().Fingerprint );
        }

        [TestMethod]
        public void StoppedJustAfterUpdatingWebConfig_FinishesWithoutUpdatingAgain()
        {
            AddSignatures( 2 );
            Scan();
            Assert.AreEqual( 0, Run( _allYes ) );
            _site.Execute( "UPDATE [_KeyRotationRun] SET [State] = 'Converting'" );

            Assert.AreEqual( 0, Run( "yes" ), _output );

            Assert.AreEqual( "Complete", _site.GetValue<string>( "SELECT [State] FROM [_KeyRotationRun]" ) );
            Assert.AreEqual( 1, Directory.GetFiles( _work, "web.config.*.backup" ).Length );
        }

        [TestMethod]
        public void DataChangedAfterConverting_FailsVerification()
        {
            AddSignatures( 3 );
            Scan();
            Assert.AreEqual( 1, Run( "yes", "yes", "no" ) );
            _site.Execute( "UPDATE [SignatureDocument] SET [SignatureDataEncrypted] = @0 WHERE [Id] = 2", TestSite.Encrypt( "saved by Rock" ) );

            Assert.ThrowsException<ToolException>( () => Run( _resumeYes ) );

            StringAssert.Contains( _output, "row 2: the new key can't read it" );
            Assert.AreEqual( 2, RockSite.Load( _site.Folder ).Keys.Count, "web.config isn't changed." );
        }

        [TestMethod]
        public void UnmarkedDisplayCopies_FailVerification()
        {
            AddKioskSetting( _current.GetIdKey( 7 ) );
            Scan();
            Assert.AreEqual( 1, Run( "yes", "yes", "no" ) );
            _site.Execute( "UPDATE [AttributeValue] SET [IsPersistedValueDirty] = 0" );

            Assert.ThrowsException<ToolException>( () => Run( _resumeYes ) );
            StringAssert.Contains( _output, "row 1: its display copies aren't marked out of date" );
        }

        [TestMethod]
        public void RowChangedAfterReading_SavesNothingInTheBatch()
        {
            AddSignatures( 3 );

            using ( var database = new RunDatabase( _site.ConnectionString ) )
            {
                var store = new ProgressStore( database );
                var run = new RunRecord { RunId = Guid.NewGuid(), RockVersion = "", Profile = "", RunFileHash = "", OldKeyFingerprint = "", NewKeyFingerprint = "" };
                var source = RowSource.ForKnown( Profile.For( "17.14.1" ).Locations.Single( l => l.Table == "SignatureDocument" ) );
                var rows = new LocationConverter( database, new[] { _current }, new RockKey( "new" ) ).Convert( source ).Single();
                store.Start( run, new[] { source.Name } );
                _site.Execute( "UPDATE [SignatureDocument] SET [SignatureDataEncrypted] = 'changed' WHERE [Id] = 2" );
                var before = _site.GetValue<int>( "SELECT CHECKSUM_AGG( BINARY_CHECKSUM( * ) ) FROM [SignatureDocument]" );

                Assert.ThrowsException<ToolException>( () => store.SaveBatch( run, source, long.MinValue, rows ) );

                Assert.AreEqual( before, _site.GetValue<int>( "SELECT CHECKSUM_AGG( BINARY_CHECKSUM( * ) ) FROM [SignatureDocument]" ) );
                Assert.AreEqual( (0L, long.MinValue), (store.GetProgress( run, source.Name ).Rows, store.GetProgress( run, source.Name ).LastId) );
            }
        }

        [TestMethod]
        public void ContinuingWithTheWrongFiles_IsRefused()
        {
            AddSignatures( 1 );
            Scan();
            Assert.AreEqual( 1, Run( "yes", "yes", "no" ) );

            File.Move( GetPath( "key.json" ), GetPath( "real-key.json" ) );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _resumeYes ) ).Message, "can't be opened" );
            KeyFile.Create( GetPath( "key.json" ), "x" );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _resumeYes ) ).Message, "isn't the key file" );
            File.Delete( GetPath( "key.json" ) );
            File.Move( GetPath( "real-key.json" ), GetPath( "key.json" ) );

            File.AppendAllText( GetPath( "run.json" ), " " );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _resumeYes ) ).Message, "isn't the run file" );
            File.WriteAllText( GetPath( "run.json" ), File.ReadAllText( GetPath( "run.json" ) ).TrimEnd() );

            var config = File.ReadAllText( ConfigPath );
            File.WriteAllText( ConfigPath, config.Replace( TestSite.OldKeyText, "something else" ) );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _resumeYes ) ).Message, "Put the old web.config back" );
            File.WriteAllText( ConfigPath, config );

            Assert.AreEqual( 0, Run( _resumeYes ), _output );
        }

        [TestMethod]
        public void LockReleasedAMomentLater_IsWaitedFor()
        {
            using ( var closing = new RunDatabase( _site.ConnectionString ) )
            using ( var next = new RunDatabase( _site.ConnectionString ) )
            {
                closing.LockOutOtherCopies();
                Assert.IsFalse( next.TryLockOutOtherCopies() );

                using ( new Timer( _ => closing.Dispose(), null, 1000, Timeout.Infinite ) )
                {
                    next.LockOutOtherCopies();
                }
            }
        }

        [TestMethod]
        public void UnsafeConditions_StopANewRun()
        {
            AddSignatures( 1 );
            Scan();

            using ( var other = new SqlConnection( new SqlConnectionStringBuilder( _site.ConnectionString ) { ApplicationName = "Rock" }.ConnectionString ) )
            {
                other.Open();
                StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _allYes ) ).Message, "Rock on" );
            }

            using ( var other = new RunDatabase( _site.ConnectionString ) )
            {
                other.LockOutOtherCopies();
                StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _allYes ) ).Message, "already running" );
            }

            AddSignatures( 1 );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _allYes ) ).Message, "Do another quick scan" );
            _site.Execute( "DELETE [SignatureDocument] WHERE [Id] = 2" );

            _site.UseReadOnlyLogin();
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Run( _allYes ) ).Message, "isn't allowed to" );
        }

        [TestMethod]
        public void KeyFile_IsPrivateAndOutsideTheWebsite()
        {
            KeyFile.Create( GetPath( "key.json" ), "x" );

            var rules = File.GetAccessControl( GetPath( "key.json" ) ).GetAccessRules( true, true, typeof( SecurityIdentifier ) ).Cast<FileSystemAccessRule>().Select( r => r.IdentityReference.Value ).Distinct().ToArray();

            CollectionAssert.AreEquivalent( new[] { "S-1-5-32-544", WindowsIdentity.GetCurrent().User.Value }, rules );
            Assert.ThrowsException<ToolException>( () => KeyFile.Create( GetPath( "key.json" ), "x" ), "A key file is never replaced." );

            Scan();
            var options = CreateOptions();
            options.KeyFilePath = Path.Combine( _site.Folder, "bin", "key.json" );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => new RunCommand( TextReader.Null, TextWriter.Null, CancellationToken.None ).Run( options ) ).Message, "outside the website" );
        }

        [TestMethod]
        public void Triggers_NeedApproval()
        {
            AddSignatures( 2 );
            _site.Execute( "CREATE TABLE [Audit] ( [Id] INT )" );
            _site.Execute( "CREATE TRIGGER [CustomTrigger] ON [SignatureDocument] AFTER UPDATE AS INSERT INTO [Audit] SELECT [Id] FROM inserted CROSS JOIN ( VALUES ( 1 ), ( 2 ) ) v( x )" );
            Scan();

            Assert.AreEqual( 1, Run( "no" ) );
            StringAssert.Contains( _output, "CustomTrigger" );
            Assert.AreEqual( 0, Run( new[] { "yes" }.Concat( _allYes ).ToArray() ), _output );
            Assert.AreEqual( 4, _site.GetValue<int>( "SELECT COUNT( * ) FROM [Audit]" ), "The trigger's own row count doesn't confuse the check." );
        }

        [TestMethod]
        public void UpdateConfig_UpdatesAnotherServer()
        {
            AddSignatures( 1 );
            Scan();
            var original = File.ReadAllText( ConfigPath );

            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => { KeyFile.Create( GetPath( "other.json" ), "x" ); UpdateConfig( "other.json", "yes" ); } ).Message, "No rotation was found" );
            Assert.AreEqual( 1, Run( "yes", "yes", "no" ) );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => UpdateConfig( "key.json", "yes" ) ).Message, "isn't finished" );
            Assert.AreEqual( original, File.ReadAllText( ConfigPath ) );

            Assert.AreEqual( 0, Run( _resumeYes ), _output );
            var updated = File.ReadAllText( ConfigPath );
            Assert.AreEqual( 0, UpdateConfig( "key.json" ) );
            StringAssert.Contains( _output, "already has the new key" );

            // From here on the folder stands in for another server that shares the database.
            File.WriteAllText( ConfigPath, original );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => UpdateConfig( "other.json", "yes" ) ).Message, "isn't the key file" );
            Assert.AreEqual( 1, UpdateConfig( "key.json", "no" ) );
            Assert.AreEqual( original, File.ReadAllText( ConfigPath ) );
            DeleteConfigBackups();
            Assert.AreEqual( 0, UpdateConfig( "key.json", "yes" ), _output );
            Assert.AreEqual( updated, File.ReadAllText( ConfigPath ) );
            Assert.AreEqual( original, File.ReadAllText( Directory.GetFiles( _work, "web.config.*.backup" ).Single() ) );

            DeleteConfigBackups();
            var different = original.Replace( TestSite.OldKeyText, "something else" );
            File.WriteAllText( ConfigPath, different );
            Assert.AreEqual( 1, UpdateConfig( "key.json", "no" ) );
            StringAssert.Contains( _output, "aren't the same as the ones the rotation started with" );
            Assert.AreEqual( different, File.ReadAllText( ConfigPath ) );
            Assert.AreEqual( 0, UpdateConfig( "key.json", "yes", "yes" ), _output );
            Assert.AreEqual( updated, File.ReadAllText( ConfigPath ) );
        }

        [TestMethod]
        public void Status_ShowsEachStage()
        {
            AddKioskSetting( _current.GetIdKey( 7 ) );
            AddSignatures( 3 );
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( 'plain' ), ( 'EAAAAdamaged' )" );
            Scan();
            StringAssert.Contains( GetStatus(), "No rotation was found" );

            using ( var stop = new CancellationTokenSource() )
            {
                stop.Cancel();
                Run( _allYes, stop.Token, 2 );
            }

            var status = GetStatus();
            StringAssert.Contains( status, "           2           0           0  SignatureDocument.SignatureDataEncrypted (partly converted)" );
            StringAssert.Contains( status, "Mobile Check-in setting Kiosk (not started)" );
            StringAssert.Contains( status, "NOT been updated" );
            StringAssert.Contains( status, "KEEP ROCK OFFLINE" );

            Assert.AreEqual( 0, Run( _resumeYes ), _output );
            status = GetStatus();
            StringAssert.Contains( status, "           3           1           1  SignatureDocument.SignatureDataEncrypted\r\n" );
            StringAssert.Contains( status, ", finished " );
            StringAssert.Contains( status, "has the new key" );
            StringAssert.Contains( status, "1 rows have display copies" );

            _site.Execute( "UPDATE [AttributeValue] SET [IsPersistedValueDirty] = 0" );
            StringAssert.Contains( GetStatus(), "No display copies are waiting" );
        }

        [TestMethod]
        public void Cleanup_DeletesOnlyAFinishedRunsTables()
        {
            AddKioskSetting( _current.GetIdKey( 7 ) );
            Scan();
            var original = File.ReadAllText( ConfigPath );
            var tables = _site.GetValue<int>( "SELECT COUNT( * ) FROM sys.tables" );

            Assert.AreEqual( 0, RunCleanup() );
            StringAssert.Contains( _output, "nothing to clean up" );

            Assert.AreEqual( 1, Run( "yes", "yes", "no" ) );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => RunCleanup( "yes" ) ).Message, "isn't finished" );
            Assert.AreEqual( 0, Run( _resumeYes ), _output );

            var updated = File.ReadAllText( ConfigPath );
            File.WriteAllText( ConfigPath, original );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => RunCleanup( "yes" ) ).Message, "Use update-config first" );
            File.WriteAllText( ConfigPath, updated );

            Assert.AreEqual( 1, RunCleanup( "no" ) );
            StringAssert.Contains( _output, "1 rows have display copies" );
            Assert.AreEqual( tables + 3, _site.GetValue<int>( "SELECT COUNT( * ) FROM sys.tables" ) );

            Assert.AreEqual( 0, RunCleanup( "yes" ) );
            Assert.AreEqual( tables, _site.GetValue<int>( "SELECT COUNT( * ) FROM sys.tables" ) );
            Assert.IsTrue( File.Exists( GetPath( "key.json" ) ), "The operator deletes the key file." );

            // The next rotation can start.
            File.Delete( GetPath( "key.json" ) );
            File.Delete( GetPath( "run.json" ) );
            DeleteConfigBackups();
            Scan();
            Assert.AreEqual( 0, Run( _allYes ), _output );
            Assert.AreEqual( GetNewKey().GetIdKey( 7 ), _site.GetValue<string>( "SELECT [Value] FROM [AttributeValue]" ) );
        }

        private string ConfigPath => Path.Combine( _site.Folder, "web.config" );

        private void AddRock19Tables()
        {
            _site.Execute( @"
CREATE TABLE [Person] ( [Id] INT PRIMARY KEY );
CREATE TABLE [Group] ( [Id] INT PRIMARY KEY );
CREATE TABLE [Block] ( [Id] INT PRIMARY KEY, [BlockTypeId] INT NOT NULL );
CREATE TABLE [PersonPreference] ( [Id] INT IDENTITY PRIMARY KEY, [Key] NVARCHAR(250) NOT NULL, [Value] NVARCHAR(MAX) );
CREATE TABLE [AIAgentSessionAnchor] ( [Id] INT IDENTITY PRIMARY KEY, [EntityTypeId] INT NOT NULL, [PayloadJson] NVARCHAR(MAX) );" );
        }

        private void AddSignatures( int count )
        {
            for ( var i = 0; i < count; i++ )
            {
                _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 )", TestSite.Encrypt( "signature" ) );
            }
        }

        private void AddKioskSetting( params string[] values )
        {
            _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [EntityTypeId], [EntityTypeQualifierColumn], [EntityTypeQualifierValue], [Key] ) VALUES ( 30, 1, 3, 'BlockTypeId', '1', 'Kiosk' )" );

            foreach ( var value in values )
            {
                _site.Execute( "INSERT INTO [AttributeValue] ( [AttributeId], [Value] ) VALUES ( 30, @0 )", value );
            }
        }

        private void Scan( params string[] answers )
        {
            using ( var input = new StringReader( string.Join( "\n", answers ) ) )
            {
                Assert.AreEqual( 0, new ScanCommand( input, TextWriter.Null ).Run( new ScanOptions { RockFolder = _site.Folder, RunFilePath = GetPath( "run.json" ) } ) );
            }
        }

        private int Run( params string[] answers ) => Run( answers, CancellationToken.None, LocationConverter.DefaultBatchSize );

        private int Run( string[] answers, CancellationToken stop, int batchSize )
        {
            using ( var input = new StringReader( string.Join( "\n", answers ) ) )
            using ( var output = new StringWriter() )
            {
                try
                {
                    return new RunCommand( input, output, stop, batchSize ).Run( CreateOptions() );
                }
                finally
                {
                    _output = output.ToString();
                }
            }
        }

        /// <summary>
        /// Runs the real program, and kills it shortly after some text has been logged a number of times.
        /// </summary>
        /// <returns>The exit code, or <c>null</c> if it was killed.</returns>
        private int? RunProcess( string killAfter = null, int times = 0, int delay = 0 )
        {
            var target = killAfter == null ? int.MaxValue : CountInLog( killAfter ) + times;
            var start = new ProcessStartInfo( typeof( RunCommand ).Assembly.Location, $"run --rock \"{_site.Folder}\" --run-file \"{GetPath( "run.json" )}\" --key-file \"{GetPath( "key.json" )}\"" )
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };

            using ( var process = Process.Start( start ) )
            {
                var output = process.StandardOutput.ReadToEndAsync();
                var error = process.StandardError.ReadToEndAsync();

                process.StandardInput.Write( string.Concat( Enumerable.Repeat( "yes\n", 6 ) ) );
                process.StandardInput.Close();

                var hasExited = false;

                while ( !hasExited && ( killAfter == null || CountInLog( killAfter ) < target ) )
                {
                    hasExited = process.WaitForExit( 10 );
                }

                hasExited = hasExited || process.WaitForExit( delay );

                if ( !hasExited )
                {
                    process.Kill();
                    process.WaitForExit();
                }

                _output = output.Result + error.Result;

                return hasExited ? process.ExitCode : ( int? ) null;
            }
        }

        private int CountInLog( string text )
        {
            if ( !File.Exists( GetPath( "run.run.log" ) ) )
            {
                return 0;
            }

            using ( var reader = new StreamReader( new FileStream( GetPath( "run.run.log" ), FileMode.Open, FileAccess.Read, FileShare.ReadWrite ) ) )
            {
                return reader.ReadToEnd().Split( new[] { text }, StringSplitOptions.None ).Length - 1;
            }
        }

        private int UpdateConfig( string keyFile, params string[] answers ) => Capture( answers, ( input, output ) => new UpdateConfigCommand( input, output ).Run( _site.Folder, GetPath( keyFile ) ) );

        private int RunCleanup( params string[] answers ) => Capture( answers, ( input, output ) => new CleanupCommand( input, output ).Run( _site.Folder ) );

        private string GetStatus()
        {
            using ( var output = new StringWriter() )
            {
                new StatusCommand( output ).Run( _site.Folder );
                return output.ToString();
            }
        }

        private int Capture( string[] answers, Func<TextReader, TextWriter, int> command )
        {
            using ( var input = new StringReader( string.Join( "\n", answers ) ) )
            using ( var output = new StringWriter() )
            {
                var exitCode = command( input, output );
                _output = output.ToString();
                return exitCode;
            }
        }

        // Backups are named to the second, which two updates in one test can share.
        private void DeleteConfigBackups() => Directory.GetFiles( _work, "web.config.*.backup" ).ToList().ForEach( File.Delete );

        private RunOptions CreateOptions() => new RunOptions { RockFolder = _site.Folder, RunFilePath = GetPath( "run.json" ), KeyFilePath = GetPath( "key.json" ) };

        private RockKey GetNewKey() => new RockKey( KeyFile.Load( GetPath( "key.json" ) ).DataEncryptionKey );

        private long GetConvertedCount() => _site.GetValue<long>( "SELECT SUM( [ConvertedCount] ) FROM [_KeyRotationProgress]" );

        private string GetPath( string fileName ) => Path.Combine( _work, fileName );

        private string Decrypt( string sql, RockKey key ) => DecryptValue( _site.GetValue<string>( sql ), key );

        private static string DecryptValue( string value, RockKey key )
        {
            Assert.IsTrue( NormalEncryption.TryDecrypt( value, key, out var plain, out _ ), "The new key doesn't decrypt it." );

            return Encoding.UTF8.GetString( plain );
        }

        private List<string> ReadAll( string sql )
        {
            var values = new List<string>();

            using ( var connection = new SqlConnection( _site.ConnectionString ) )
            using ( var command = new SqlCommand( sql, connection ) )
            {
                connection.Open();

                using ( var reader = command.ExecuteReader() )
                {
                    while ( reader.Read() )
                    {
                        values.Add( reader.GetString( 0 ) );
                    }
                }
            }

            return values;
        }
    }
}
