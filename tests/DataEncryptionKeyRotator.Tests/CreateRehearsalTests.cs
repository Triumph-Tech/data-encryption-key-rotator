using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Security;
using System.Security.AccessControl;
using System.Security.Principal;
using System.Threading;

using DataEncryptionKeyRotator.Running;
using DataEncryptionKeyRotator.Scanning;
using DataEncryptionKeyRotator.Site;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    [TestCategory( "Docker" )]
    public class CreateRehearsalTests
    {
        private TestSite _site;

        // Its folder isn't used. Only its database matters, as the restored copy.
        private TestSite _copy;

        private string _work;

        private string _output;

        [TestInitialize]
        public void Initialize()
        {
            _site = new TestSite();
            _copy = new TestSite();
            _work = Directory.CreateDirectory( _site.Folder + "_work" ).FullName;

            foreach ( var site in new[] { _site, _copy } )
            {
                site.Execute( "INSERT INTO [SignatureDocument] VALUES ( @0 )", TestSite.Encrypt( "signature" ) );
            }
        }

        [TestCleanup]
        public void Cleanup()
        {
            _site?.Dispose();
            _copy?.Dispose();

            if ( _work != null )
            {
                Directory.Delete( _work, true );
            }
        }

        [TestMethod]
        public void AWholeRehearsal_ChangesOnlyTheCopy()
        {
            var realConfig = File.ReadAllBytes( Path.Combine( _site.Folder, "web.config" ) );
            var realValue = GetSignature( _site );
            var copyValue = GetSignature( _copy );

            Assert.AreEqual( 0, Create( GetDatabase( _copy ) ), _output );
            CollectionAssert.AreEqual( realConfig, File.ReadAllBytes( Path.Combine( Folder, "web.config" ) ) );

            var runFile = Path.Combine( _work, "run.json" );
            Assert.AreEqual( 0, new ScanCommand( TextReader.Null, TextWriter.Null ).Run( new ScanOptions { RockFolder = Folder, RunFilePath = runFile } ) );

            var output = new StringWriter();
            var options = new RunOptions { RockFolder = Folder, RunFilePath = runFile, KeyFilePath = Path.Combine( _work, "key.json" ) };
            Assert.AreEqual( 0, new RunCommand( new StringReader( "yes\nyes\nyes" ), output, CancellationToken.None ).Run( options ), output.ToString() );

            StringAssert.Contains( output.ToString(), $"/{GetDatabase( _copy )} and {Path.Combine( Folder, "web.config" )}." );
            Assert.AreNotEqual( copyValue, GetSignature( _copy ) );
            Assert.AreEqual( 1, RockSite.Load( Folder ).Keys.Count );
            Assert.AreEqual( realValue, GetSignature( _site ) );
            CollectionAssert.AreEqual( realConfig, File.ReadAllBytes( Path.Combine( _site.Folder, "web.config" ) ) );
            Assert.AreEqual( 0, _site.GetValue<int>( "SELECT COUNT( * ) FROM sys.tables WHERE [name] LIKE '[_]KeyRotation%'" ) );
        }

        [TestMethod]
        public void ConnectionString_IsAskedForAndNeverShown()
        {
            Assert.AreEqual( 0, Create( null, $"  {_copy.ConnectionString}  " ), _output );

            Assert.AreEqual( GetDatabase( _copy ), new SqlConnectionStringBuilder( RockSite.Load( Folder ).ConnectionString ).InitialCatalog );
            Assert.IsFalse( _output.Contains( _copy.ConnectionString ) );

            // Empty when the tests use a server with Windows sign-in.
            var password = new SqlConnectionStringBuilder( _copy.ConnectionString ).Password;
            Assert.IsFalse( password != string.Empty && _output.Contains( password ) );
        }

        [TestMethod]
        public void TheRealDatabase_IsRefusedUnderAnyName()
        {
            var otherName = new SqlConnectionStringBuilder( _site.ConnectionString );
            otherName.DataSource = otherName.DataSource.StartsWith( "127.0.0.1" ) ? otherName.DataSource.Replace( "127.0.0.1", "localhost" )
                : otherName.DataSource.StartsWith( "localhost" ) ? otherName.DataSource.Replace( "localhost", "127.0.0.1" )
                : otherName.DataSource.ToUpperInvariant();
            Assert.AreNotEqual( new SqlConnectionStringBuilder( _site.ConnectionString ).DataSource, otherName.DataSource );

            foreach ( var (database, answer) in new (string, string)[] { (GetDatabase( _site ), null), (GetDatabase( _site ).ToUpperInvariant(), null), (null, otherName.ConnectionString) } )
            {
                StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Create( database, answer ) ).Message, "real database, not a copy" );
                Assert.IsFalse( Directory.Exists( Folder ) );
            }
        }

        [TestMethod]
        public void UnreachableRealDatabase_NeedsConfirmation()
        {
            SaveConnectionStrings( $"<connectionStrings><add name=\"RockContext\" connectionString=\"Data Source=127.0.0.1,1;Initial Catalog=x;User ID=x;Password=x;Connect Timeout=2\" /></connectionStrings>" );

            Assert.AreEqual( 1, Create( null, _copy.ConnectionString, "no" ) );
            StringAssert.Contains( _output, "can't tell whether this is the same one" );
            Assert.IsFalse( Directory.Exists( Folder ) );
            Assert.AreEqual( 0, Create( null, _copy.ConnectionString, "yes" ), _output );
        }

        [TestMethod]
        [DataRow( "", "No connection string" )]
        [DataRow( "secret words", "isn't a connection string" )]
        [DataRow( "Server=x;secret=1", "isn't a connection string" )]
        [DataRow( "Server=x;User ID=a;Password=secret", "must name the database" )]
        public void BadConnectionStrings_AreRefusedWithoutQuotingThem( string text, string expected )
        {
            var message = Assert.ThrowsException<ToolException>( () => Create( null, text ) ).Message;

            StringAssert.Contains( message, expected );
            Assert.IsFalse( message.Contains( "secret" ) );
        }

        [TestMethod]
        public void OtherConnectionStrings_AreLeftOut()
        {
            var real = SecurityElement.Escape( _site.ConnectionString );
            var strings = $"<connectionStrings><add name=\"Other\" connectionString=\"other-secret\" /><add name=\"RockContext\" connectionString=\"{real}\" /></connectionStrings>";

            SaveConnectionStrings( strings );
            Assert.AreEqual( 0, Create( GetDatabase( _copy ) ), _output );
            Assert.IsFalse( File.ReadAllText( Path.Combine( Folder, "web.ConnectionStrings.config" ) ).Contains( "other-secret" ) );

            // The same, with the connection strings directly in web.config.
            Directory.Delete( Folder, true );
            var path = Path.Combine( _site.Folder, "web.config" );
            File.WriteAllText( path, File.ReadAllText( path ).Replace( "<connectionStrings configSource=\"web.ConnectionStrings.config\" />", strings ) );
            Assert.AreEqual( 0, Create( GetDatabase( _copy ) ), _output );
            Assert.IsFalse( File.ReadAllText( Path.Combine( Folder, "web.config" ) ).Contains( "other-secret" ) );
            Assert.AreEqual( GetDatabase( _copy ), new SqlConnectionStringBuilder( RockSite.Load( Folder ).ConnectionString ).InitialCatalog );
            Assert.AreEqual( 2, RockSite.Load( Folder ).Keys.Count );
            new WebConfig( Folder ).ConfirmCanUpdate();
        }

        [TestMethod]
        public void Folder_IsPrivateNewAndOutsideTheWebsite()
        {
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Create( GetDatabase( _copy ), folder: Path.Combine( _site.Folder, "rehearsal" ) ) ).Message, "outside the website" );

            Assert.AreEqual( 0, Create( GetDatabase( _copy ) ), _output );
            StringAssert.Contains( Assert.ThrowsException<ToolException>( () => Create( GetDatabase( _copy ) ) ).Message, "isn't empty" );

            foreach ( var name in new[] { "web.config", "web.ConnectionStrings.config" } )
            {
                var users = File.GetAccessControl( Path.Combine( Folder, name ) ).GetAccessRules( true, true, typeof( SecurityIdentifier ) ).Cast<FileSystemAccessRule>().Select( r => r.IdentityReference.Value ).Distinct().ToArray();

                CollectionAssert.AreEquivalent( new[] { "S-1-5-32-544", WindowsIdentity.GetCurrent().User.Value }, users );
            }
        }

        private string Folder => Path.Combine( _work, "site" );

        private int Create( string database, string connectionString = null, string answer = "", string folder = null )
        {
            using ( var output = new StringWriter() )
            {
                try
                {
                    return new CreateRehearsalCommand( new StringReader( answer ), output, () => connectionString ).Run( _site.Folder, folder ?? Folder, database );
                }
                finally
                {
                    _output = output.ToString();
                }
            }
        }

        private void SaveConnectionStrings( string xml ) => File.WriteAllText( Path.Combine( _site.Folder, "web.ConnectionStrings.config" ), xml );

        private static string GetDatabase( TestSite site ) => new SqlConnectionStringBuilder( site.ConnectionString ).InitialCatalog;

        private static string GetSignature( TestSite site ) => site.GetValue<string>( "SELECT [SignatureDataEncrypted] FROM [SignatureDocument]" );
    }
}
