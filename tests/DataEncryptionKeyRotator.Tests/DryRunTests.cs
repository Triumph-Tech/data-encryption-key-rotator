using System;
using System.Data.SqlClient;
using System.IO;
using System.Linq;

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
    public class DryRunTests
    {
        private TestSite _site;

        private string _output;

        [TestInitialize]
        public void Initialize() => _site = new TestSite();

        [TestCleanup]
        public void Cleanup() => _site?.Dispose();

        [TestMethod]
        public void EveryRowIsCountedAndNothingChanges()
        {
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 ), ( @1 ), ( 'plain' ), ( 'EAAAAdamaged' ), ( '' ), ( NULL )", TestSite.Encrypt( "current" ), TestSite.Encrypt( "old", TestSite.OldKeyText ) );
            _site.Execute( "CREATE TABLE [Plugin] ( [Key] BIGINT PRIMARY KEY, [Secret] VARCHAR(200), [Log] VARCHAR(200) )" );
            _site.Execute( "INSERT INTO [Plugin] VALUES ( -5, @0, @0 ), ( 5000000000, @0, 'x' ), ( 7, 'plain', 'x' )", TestSite.Encrypt( "plugin" ) );
            Scan( "convert", "ignore" );
            var before = GetChecksum();

            var result = DryRun();

            Assert.AreEqual( (2L, 1L, 1L), GetCounts( result, "SignatureDocument.SignatureDataEncrypted" ) );
            Assert.AreEqual( (2L, 0L, 0L), GetCounts( result, "Plugin.Secret" ) );
            Assert.IsFalse( result.Locations.Any( l => l.Name == "Plugin.Log" ), "Ignored locations aren't converted." );
            Assert.AreEqual( 1, result.ProblemCount );
            Assert.AreEqual( 0, result.MissingPermissions.Count );
            Assert.AreEqual( 0, result.Triggers.Count );
            Assert.AreEqual( before, GetChecksum() );
            Assert.IsFalse( _output.Contains( "WARNING" ), _output );

            var log = File.ReadAllText( GetPath( "run.dry-run.log" ) );

            StringAssert.Contains( log, "SignatureDocument.SignatureDataEncrypted, row 4: Undecryptable" );
            Assert.IsFalse( ( log + File.ReadAllText( GetPath( "run.dry-run.json" ) ) ).Contains( "EAAAA" ) );
        }

        [TestMethod]
        public void Batches_ReadEveryRowOnce()
        {
            for ( var i = 0; i < 7; i++ )
            {
                _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 )", TestSite.Encrypt( "secret" ) );
            }

            _site.Execute( "DELETE [SignatureDocument] WHERE [Id] = 4" );

            using ( var database = new RunDatabase( _site.ConnectionString ) )
            {
                var source = RowSource.ForKnown( Profile.For( "17.14.1" ).Locations.Single( l => l.Table == "SignatureDocument" ) );
                var converter = new LocationConverter( database, RockSite.Load( _site.Folder ).Keys, new RockKey( "new" ), 3 );

                CollectionAssert.AreEqual( new long[] { 1, 2, 3, 5, 6, 7 }, converter.Convert( source ).SelectMany( b => b ).Select( r => r.Id ).ToArray() );
                CollectionAssert.AreEqual( new long[] { 5, 6, 7 }, converter.Convert( source, 3 ).Single().Select( r => r.Id ).ToArray(), "Resuming starts after the last Id." );
            }
        }

        [TestMethod]
        public void ChangedCounts_AreAWarning()
        {
            Scan();
            _site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 )", TestSite.Encrypt( "added after the scan" ) );

            DryRun();

            StringAssert.Contains( _output, "WARNING: The run file expected 0 rows, but there are 1" );
        }

        [TestMethod]
        public void Triggers_AreListed()
        {
            _site.Execute( "CREATE TRIGGER [CustomTrigger] ON [SignatureDocument] AFTER UPDATE AS RETURN" );
            Scan();

            CollectionAssert.AreEqual( new[] { "[dbo].[SignatureDocument]: CustomTrigger" }, DryRun().Triggers );
        }

        [TestMethod]
        public void MissingPermissions_AreListed()
        {
            Scan();
            _site.UseReadOnlyLogin();

            var missing = DryRun().MissingPermissions;

            CollectionAssert.Contains( missing, "Update [dbo].[AttributeValue]" );
            CollectionAssert.Contains( missing, "Create tables" );
        }

        [TestMethod]
        public void RunFileForAnotherDatabase_IsRefused()
        {
            Scan();
            var runFile = RunFile.Load( GetPath( "run.json" ) );
            runFile.Database = "other-server/Rock";
            File.Delete( GetPath( "run.json" ) );
            runFile.Save( GetPath( "run.json" ) );

            StringAssert.Contains( Assert.ThrowsException<ToolException>( DryRun ).Message, "other-server/Rock" );
        }

        [TestMethod]
        public void RunFileWithoutAKnownLocation_IsRefused()
        {
            Scan();
            var runFile = RunFile.Load( GetPath( "run.json" ) );
            runFile.Locations.RemoveAt( 0 );
            File.Delete( GetPath( "run.json" ) );
            runFile.Save( GetPath( "run.json" ) );

            StringAssert.Contains( Assert.ThrowsException<ToolException>( DryRun ).Message, "don't match this version of the tool" );
        }

        [TestMethod]
        public void RemovedPluginTable_IsRefused()
        {
            _site.Execute( "CREATE TABLE [Plugin] ( [Id] INT PRIMARY KEY, [Secret] VARCHAR(200) )" );
            _site.Execute( "INSERT INTO [Plugin] VALUES ( 1, @0 )", TestSite.Encrypt( "plugin" ) );
            Scan( "convert" );
            _site.Execute( "DROP TABLE [Plugin]" );

            StringAssert.Contains( Assert.ThrowsException<ToolException>( DryRun ).Message, "Plugin.Secret no longer exists" );
        }

        private void Scan( params string[] answers )
        {
            using ( var input = new StringReader( string.Join( Environment.NewLine, answers ) ) )
            {
                Assert.AreEqual( 0, new ScanCommand( input, TextWriter.Null ).Run( new ScanOptions { RockFolder = _site.Folder, RunFilePath = GetPath( "run.json" ) } ) );
            }
        }

        private DryRunResult DryRun()
        {
            using ( var output = new StringWriter() )
            {
                var result = new DryRunCommand( output ).Run( new RunOptions { RockFolder = _site.Folder, RunFilePath = GetPath( "run.json" ), IsDryRun = true } );

                _output = output.ToString();
                return result;
            }
        }

        /// <summary>
        /// Gets a checksum of every row, plus the number of tables.
        /// </summary>
        private string GetChecksum()
        {
            using ( var connection = new SqlConnection( _site.ConnectionString ) )
            using ( var command = new SqlCommand( "SELECT CONCAT( ( SELECT CHECKSUM_AGG( BINARY_CHECKSUM( * ) ) FROM [SignatureDocument] ), '/', ( SELECT CHECKSUM_AGG( BINARY_CHECKSUM( * ) ) FROM [Plugin] ), '/', ( SELECT COUNT( * ) FROM sys.tables ) )", connection ) )
            {
                connection.Open();
                return ( string ) command.ExecuteScalar();
            }
        }

        private string GetPath( string fileName ) => Path.Combine( _site.Folder, fileName );

        private static (long, long, long) GetCounts( DryRunResult result, string name )
        {
            var location = result.Locations.Single( l => l.Name == name );

            return (location.Converted, location.PlainText, location.Problems);
        }
    }
}
