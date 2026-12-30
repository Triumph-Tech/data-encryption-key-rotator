using System;
using System.IO;
using System.Linq;

using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Scanning;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    [TestCategory( "Docker" )]
    public class ScanTests
    {
        private TestSite _site;

        private string _output;

        [TestInitialize]
        public void Initialize() => _site = new TestSite();

        [TestCleanup]
        public void Cleanup() => _site?.Dispose();

        [TestMethod]
        public void KnownLocations_AreCountedWithoutQuestions()
        {
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 ), ( '' ), ( NULL )", TestSite.Encrypt( "signature" ) );
            _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [EntityTypeId], [Key] ) VALUES ( 10, 2, 1, 'Secret' )" );
            _site.Execute( "INSERT INTO [AttributeValue] ( [AttributeId], [Value] ) VALUES ( 10, @0 ), ( 10, 'plain text' )", TestSite.Encrypt( "secret" ) );
            _site.Execute( "INSERT INTO [AttributeValueHistorical] ( [AttributeValueId], [Value] ) VALUES ( 1, @0 )", TestSite.Encrypt( "past secret" ) );

            // A Text field that Rock encrypts at startup.
            _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [EntityTypeId], [EntityTypeQualifierColumn], [EntityTypeQualifierValue], [Key] ) VALUES ( 11, 1, 2, 'Class', 'Rock.Jobs.IndexRockSite', 'Password' )" );
            _site.Execute( "INSERT INTO [AttributeValue] ( [AttributeId], [Value] ) VALUES ( 11, @0 )", TestSite.Encrypt( "job password" ) );

            var runFile = Scan( "run.json" );

            Assert.AreEqual( 1, Count( runFile, "SignatureDocument.SignatureDataEncrypted" ) );
            Assert.AreEqual( 3, Count( runFile, "Encrypted attribute values" ) );
            Assert.AreEqual( 1, Count( runFile, "Encrypted attribute history" ) );
            Assert.IsTrue( runFile.Locations.All( l => l.Action == LocationAction.Convert && l.Unknown == null ) );
            Assert.AreEqual( 0, runFile.ManualWork.Count );
        }

        [TestMethod]
        public void SkippedColumns_AreShownAndNotSearched()
        {
            _site.Execute( "CREATE TABLE [Communication] ( [Id] INT IDENTITY PRIMARY KEY, [Message] NVARCHAR(MAX), [Subject] NVARCHAR(MAX) )" );
            _site.Execute( "INSERT INTO [Communication] VALUES ( @0, NULL ), ( NULL, @1 )", TestSite.Encrypt( "message" ), TestSite.Encrypt( "subject" ) );
            _site.Execute( "CREATE TABLE [_com_example_Communication] ( [Id] INT IDENTITY PRIMARY KEY, [Message] NVARCHAR(MAX) )" );
            _site.Execute( "INSERT INTO [_com_example_Communication] VALUES ( @0 )", TestSite.Encrypt( "plugin" ) );

            var runFile = Scan( "run.json", "ignore", "ignore" );

            CollectionAssert.AreEquivalent( new[] { "Communication.Subject", "_com_example_Communication.Message" }, runFile.Locations.Where( l => l.Unknown != null ).Select( l => l.Name ).ToArray() );
            CollectionAssert.DoesNotContain( runFile.SearchedColumns.ToList(), "Communication.Message" );
            StringAssert.Contains( _output, "  Communication.Message: email text" );
        }

        [TestMethod]
        public void UnknownAttributes_EachGetTheirOwnQuestion()
        {
            _site.Execute( "INSERT INTO [Attribute] ( [Id], [FieldTypeId], [EntityTypeId], [Key], [Name] ) VALUES ( 20, 1, 1, 'PluginPassword', 'Plugin Password' ), ( 21, 1, 1, 'OldPayload', 'Old Payload' )" );
            _site.Execute( "INSERT INTO [AttributeValue] ( [AttributeId], [Value], [PersistedTextValue] ) VALUES ( 20, @0, @0 ), ( 21, @1, @1 ), ( 21, @2, @2 ), ( 21, 'plain', 'plain' )",
                TestSite.Encrypt( "password" ), TestSite.Encrypt( "payload" ), TestSite.Encrypt( "old payload", TestSite.OldKeyText ) );

            var runFile = Scan( "run.json", "convert", "ignore" );
            var unknown = runFile.Locations.Where( l => l.Unknown != null ).ToList();

            Assert.AreEqual( 2, unknown.Count );
            Assert.AreEqual( (20, LocationAction.Convert, 1L), (unknown[0].Unknown.AttributeId, unknown[0].Action, unknown[0].ExpectedCount) );
            Assert.AreEqual( (21, LocationAction.Ignore, 2L), (unknown[1].Unknown.AttributeId, unknown[1].Action, unknown[1].ExpectedCount) );
            StringAssert.Contains( _output, "\"Plugin Password\" (key PluginPassword, Text field on Rock.Model.Person)" );
        }

        [TestMethod]
        public void UnknownTables_AreFoundInAnySchema()
        {
            _site.Execute( "CREATE SCHEMA [plugin]" );
            _site.Execute( "CREATE TABLE [plugin].[Odd]]Name] ( [Id] BIGINT PRIMARY KEY, [Secret] VARCHAR(200) )" );
            _site.Execute( "INSERT INTO [plugin].[Odd]]Name] VALUES ( 5000000000, @0 ), ( 2, LOWER( @0 ) )", TestSite.Encrypt( "secret" ) );

            var unknown = Scan( "run.json", "convert" ).Locations.Single( l => l.Unknown != null );

            Assert.AreEqual( "plugin.Odd]Name.Secret", unknown.Name );
            Assert.AreEqual( 1, unknown.ExpectedCount );
            StringAssert.Contains( _output, "Sample row Ids: 5000000000" );
        }

        [TestMethod]
        public void DataThatCannotBeConverted_IsReportedWithoutQuestions()
        {
            _site.Execute( "CREATE TABLE [NoKey] ( [Secret] NVARCHAR(MAX) ); CREATE TABLE [PluginNote] ( [Id] INT PRIMARY KEY, [Body] NVARCHAR(MAX) )" );
            _site.Execute( "INSERT INTO [NoKey] VALUES ( @0 ); INSERT INTO [PluginNote] VALUES ( 1, 'token=' + @0 + ';' ), ( 2, 'Part EAAAA-1' )", TestSite.Encrypt( "secret" ) );

            var runFile = Scan( "run.json" );

            CollectionAssert.AreEquivalent( new[] { "NoKey.Secret", "PluginNote.Body" }, runFile.ManualWork.Select( m => m.Name ).ToArray() );
            Assert.IsTrue( runFile.ManualWork.All( m => m.Count == 1 ) );
            Assert.IsTrue( runFile.Locations.All( l => l.Unknown == null ) );
        }

        [TestMethod]
        public void UnansweredQuestion_WritesNoRunFile()
        {
            AddPluginTable( "PluginSetting" );

            Assert.AreEqual( 1, Run( "run.json", null, "yes" ) );
            Assert.IsFalse( File.Exists( GetPath( "run.json" ) ) );
        }

        [TestMethod]
        public void QuickScan_ReusesAnswersAndAsksOnlyAboutNewColumns()
        {
            AddPluginTable( "FirstPlugin" );
            var full = Scan( "full.json", "ignore" );

            _site.Execute( "INSERT INTO [FirstPlugin] VALUES ( 2, @0 )", TestSite.Encrypt( "added later" ) );
            AddPluginTable( "SecondPlugin" );
            Assert.AreEqual( 0, Run( "quick.json", "full.json", "convert" ) );

            var quick = RunFile.Load( GetPath( "quick.json" ) );
            var unknown = quick.Locations.Where( l => l.Unknown != null ).ToDictionary( l => l.Name );

            Assert.AreEqual( 2, unknown.Count );
            Assert.AreEqual( (LocationAction.Ignore, 2L), (unknown["FirstPlugin.Secret"].Action, unknown["FirstPlugin.Secret"].ExpectedCount) );
            Assert.AreEqual( LocationAction.Convert, unknown["SecondPlugin.Secret"].Action );
            Assert.AreEqual( full.FullScanUtc, quick.FullScanUtc );
            CollectionAssert.Contains( quick.SearchedColumns, "SecondPlugin.Secret" );
            StringAssert.Contains( _output, "Searching 1 new text columns in 1 tables" );
            Assert.IsFalse( _output.Contains( "WARNING" ) );
        }

        [TestMethod]
        public void QuickScan_WarnsWhenTheFullScanIsOld()
        {
            var full = Scan( "full.json" );

            full.FullScanUtc = DateTime.UtcNow.AddDays( -8 );
            full.Save( GetPath( "old.json" ) );
            Assert.AreEqual( 0, Run( "quick.json", "old.json" ) );

            StringAssert.Contains( _output, "WARNING: That is more than 7 days" );
        }

        [TestMethod]
        public void MissingColumn_StopsTheScan()
        {
            _site.Execute( "ALTER TABLE [SignatureDocument] DROP COLUMN [SignatureDataEncrypted]" );

            var ex = Assert.ThrowsException<ToolException>( () => Run( "run.json", null ) );

            StringAssert.Contains( ex.Message, "SignatureDocument.SignatureDataEncrypted" );
        }

        [TestMethod]
        public void ExistingRunFile_IsNeverReplaced()
        {
            File.WriteAllText( GetPath( "run.json" ), "keep me" );

            Assert.ThrowsException<ToolException>( () => Run( "run.json", null ) );
            Assert.AreEqual( "keep me", File.ReadAllText( GetPath( "run.json" ) ) );
        }

        [TestMethod]
        public void UnsupportedRelease_StopsTheScan()
        {
            using ( var site = new TestSite( "17.14.2" ) )
            {
                var ex = Assert.ThrowsException<ToolException>( () => new ScanCommand( TextReader.Null, TextWriter.Null ).Run( new ScanOptions { RockFolder = site.Folder, RunFilePath = GetPath( "run.json" ) } ) );

                StringAssert.Contains( ex.Message, "Rock 17.14.2 hasn't been validated" );
            }
        }

        [TestMethod]
        public void OverlappingLocations_StopTheScan()
        {
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( 'x' )" );

            using ( var database = new ScanDatabase( _site.ConnectionString ) )
            {
                Assert.ThrowsException<ToolException>( () => database.ConfirmLocations( new[]
                {
                    new Location( "A", "SignatureDocument", "SignatureDataEncrypted", "t.[Id] > 0" ),
                    new Location( "B", "SignatureDocument", "SignatureDataEncrypted", "t.[Id] = 1" )
                } ) );
            }
        }

        [TestMethod]
        public void RunFile_NeverContainsKeysOrValues()
        {
            AddPluginTable( "PluginSetting" );
            Scan( "run.json", "convert" );

            var text = File.ReadAllText( GetPath( "run.json" ) ) + _output;

            Assert.IsFalse( text.Contains( "EAAAA" ) );
            Assert.IsFalse( text.Contains( "made-up" ) );
        }

        private void AddPluginTable( string name )
        {
            _site.Execute( $"CREATE TABLE [{name}] ( [Id] INT PRIMARY KEY, [Secret] NVARCHAR(MAX) )" );
            _site.Execute( $"INSERT INTO [{name}] VALUES ( 1, @0 )", TestSite.Encrypt( "made-up secret" ) );
        }

        private RunFile Scan( string fileName, params string[] answers )
        {
            Assert.AreEqual( 0, Run( fileName, null, answers ) );

            return RunFile.Load( GetPath( fileName ) );
        }

        private int Run( string fileName, string earlierFileName, params string[] answers )
        {
            using ( var input = new StringReader( string.Join( Environment.NewLine, answers ) ) )
            using ( var output = new StringWriter() )
            {
                try
                {
                    return new ScanCommand( input, output ).Run( new ScanOptions
                    {
                        RockFolder = _site.Folder,
                        RunFilePath = GetPath( fileName ),
                        EarlierRunFilePath = earlierFileName == null ? null : GetPath( earlierFileName )
                    } );
                }
                finally
                {
                    _output = output.ToString();
                }
            }
        }

        private string GetPath( string fileName ) => Path.Combine( _site.Folder, fileName );

        private static long Count( RunFile runFile, string name ) => runFile.Locations.Single( l => l.Name == name ).ExpectedCount;
    }
}
