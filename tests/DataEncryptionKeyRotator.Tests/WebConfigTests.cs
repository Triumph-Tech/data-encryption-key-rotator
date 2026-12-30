using System;
using System.IO;
using System.Linq;
using System.Text;

using DataEncryptionKeyRotator.Site;

using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    [TestClass]
    public class WebConfigTests
    {
        private const string NewKey = "bmV3+a/2V5==";

        private string _folder;

        [TestInitialize]
        public void Initialize() => _folder = Directory.CreateDirectory( Path.Combine( Path.GetTempPath(), $"KeyRotatorTest_{Guid.NewGuid():N}" ) ).FullName;

        [TestCleanup]
        public void Cleanup() => Directory.Delete( _folder, true );

        [TestMethod]
        [DataRow( "\r\n" )]
        [DataRow( "\n" )]
        public void Update_ChangesOnlyTheKeys( string newLine )
        {
            var before = @"<?xml version=""1.0""?>
<configuration>
  <!-- <appSettings><add key=""DataEncryptionKey"" value=""in a comment"" /></appSettings> -->
	<appSettings>
    <add   key=""PasswordKey""  value='a &amp; b > c'/>
    <add value = 'old &quot;current&quot; > key'   key=""DataEncryptionKey""   />  <!-- keep me -->
    <add key=""OldDataEncryptionKey"" value=""1"" />
    <add key=""OldDataEncryptionKey1""
         value=""2 > 1""></add>
    <add key=""OldDataEncryptionKey7"" value=""3"" /><add key=""Other"" value=""x"" />
    <add key=""MyOldDataEncryptionKey"" value=""y"" />
  </appSettings>
  <other><appSettings><add key=""OldDataEncryptionKey"" value=""elsewhere"" /></appSettings></other>
</configuration>
";
            var after = @"<?xml version=""1.0""?>
<configuration>
  <!-- <appSettings><add key=""DataEncryptionKey"" value=""in a comment"" /></appSettings> -->
	<appSettings>
    <add   key=""PasswordKey""  value='a &amp; b > c'/>
    <add value = 'bmV3+a/2V5=='   key=""DataEncryptionKey""   />  <!-- keep me -->
    <add key=""Other"" value=""x"" />
    <add key=""MyOldDataEncryptionKey"" value=""y"" />
  </appSettings>
  <other><appSettings><add key=""OldDataEncryptionKey"" value=""elsewhere"" /></appSettings></other>
</configuration>
";
            Assert.AreEqual( SetLines( after, newLine ), Update( SetLines( before, newLine ), new UTF8Encoding( false ) ) );
        }

        [TestMethod]
        public void Update_KeepsTheEncodingAndABackup()
        {
            var text = "<configuration><appSettings><add key=\"dataencryptionkey\" value=\"é\" /></appSettings></configuration>";

            foreach ( var encoding in new Encoding[] { new UTF8Encoding( true ), new UTF8Encoding( false ), Encoding.Unicode } )
            {
                Update( text, encoding );

                CollectionAssert.AreEqual( GetBytes( text.Replace( "é", NewKey ), encoding ), File.ReadAllBytes( ConfigPath ) );
                CollectionAssert.AreEqual( GetBytes( text, encoding ), File.ReadAllBytes( BackupPath ) );
                Assert.AreEqual( 2, Directory.GetFiles( _folder ).Length, "The temporary file is removed." );
                File.Delete( BackupPath );
            }
        }

        [TestMethod]
        public void FileThatCantBeSwapped_IsWrittenDirectly()
        {
            var text = "<configuration><appSettings><add key=\"DataEncryptionKey\" value=\"a much longer key than the new one\" /></appSettings></configuration>";

            File.WriteAllText( ConfigPath, text );

            // Not sharing Delete is what stops the swap.
            using ( File.Open( ConfigPath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite ) )
            {
                new WebConfig( _folder ).Update( NewKey, BackupPath );
            }

            Assert.AreEqual( text.Replace( "a much longer key than the new one", NewKey ), File.ReadAllText( ConfigPath ) );
            Assert.AreEqual( text, File.ReadAllText( BackupPath ) );
            Assert.AreEqual( 2, Directory.GetFiles( _folder ).Length, "The temporary file is removed." );
        }

        [TestMethod]
        public void FileThatCantBeWritten_IsLeftAlone()
        {
            var text = "<configuration><appSettings><add key=\"DataEncryptionKey\" value=\"old\" /></appSettings></configuration>";

            File.WriteAllText( ConfigPath, text );

            using ( File.Open( ConfigPath, FileMode.Open, FileAccess.Read, FileShare.Read ) )
            {
                StringAssert.Contains( Assert.ThrowsException<ToolException>( () => new WebConfig( _folder ).Update( NewKey, BackupPath ) ).Message, BackupPath );
            }

            Assert.AreEqual( text, File.ReadAllText( ConfigPath ) );
        }

        [TestMethod]
        public void UnknownEncoding_IsRefused()
        {
            File.WriteAllBytes( ConfigPath, Encoding.GetEncoding( 1252 ).GetBytes( "<?xml version=\"1.0\" encoding=\"windows-1252\"?><configuration><appSettings><add key=\"DataEncryptionKey\" value=\"é\" /></appSettings></configuration>" ) );

            Assert.ThrowsException<ToolException>( () => new WebConfig( _folder ).ConfirmCanUpdate() );
        }

        [TestMethod]
        public void ReadOnlyFile_IsRefusedBeforeStarting()
        {
            File.WriteAllText( ConfigPath, "<configuration><appSettings><add key=\"DataEncryptionKey\" value=\"x\" /></appSettings></configuration>" );
            File.SetAttributes( ConfigPath, FileAttributes.ReadOnly );

            try
            {
                Assert.ThrowsException<ToolException>( () => new WebConfig( _folder ).ConfirmCanUpdate() );
            }
            finally
            {
                File.SetAttributes( ConfigPath, FileAttributes.Normal );
            }
        }

        private string ConfigPath => Path.Combine( _folder, "web.config" );

        private string BackupPath => Path.Combine( _folder, "web.config.backup" );

        private string Update( string text, Encoding encoding )
        {
            File.WriteAllBytes( ConfigPath, GetBytes( text, encoding ) );

            var config = new WebConfig( _folder );

            config.ConfirmCanUpdate();
            CollectionAssert.AreEqual( GetBytes( text, encoding ), File.ReadAllBytes( ConfigPath ), "Checking doesn't change it." );
            config.Update( NewKey, BackupPath );

            return File.ReadAllText( ConfigPath );
        }

        private static byte[] GetBytes( string text, Encoding encoding ) => encoding.GetPreamble().Concat( encoding.GetBytes( text ) ).ToArray();

        private static string SetLines( string text, string newLine ) => text.Replace( "\r\n", "\n" ).Replace( "\n", newLine );
    }
}
