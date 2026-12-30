using System;
using System.CodeDom.Compiler;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Security;
using System.Text;

using DataEncryptionKeyRotator.Crypto;

using Microsoft.CSharp;
using Microsoft.VisualStudio.TestTools.UnitTesting;

namespace DataEncryptionKeyRotator.Tests
{
    /// <summary>
    /// A made-up Rock website folder with its own database in <see cref="SqlServerContainer"/>, holding only the tables the tool uses.
    /// </summary>
    internal sealed class TestSite : IDisposable
    {
        private const string Schema = @"
CREATE TABLE [FinancialTransaction] ( [Id] INT IDENTITY PRIMARY KEY, [CheckMicrEncrypted] NVARCHAR(MAX), [CheckMicrParts] NVARCHAR(MAX) );
CREATE TABLE [FinancialPaymentDetail] ( [Id] INT IDENTITY PRIMARY KEY, [NameOnCardEncrypted] NVARCHAR(256), [ExpirationMonthEncrypted] NVARCHAR(256), [ExpirationYearEncrypted] NVARCHAR(256) );
CREATE TABLE [SignatureDocument] ( [Id] INT IDENTITY PRIMARY KEY, [SignatureDataEncrypted] NVARCHAR(MAX) );
CREATE TABLE [RegistrationSession] ( [Id] INT IDENTITY PRIMARY KEY, [RegistrationData] NVARCHAR(MAX) );
CREATE TABLE [FieldType] ( [Id] INT PRIMARY KEY, [Name] NVARCHAR(100), [Guid] UNIQUEIDENTIFIER );
CREATE TABLE [EntityType] ( [Id] INT PRIMARY KEY, [Name] NVARCHAR(100) );
CREATE TABLE [DefinedType] ( [Id] INT PRIMARY KEY, [Guid] UNIQUEIDENTIFIER );
CREATE TABLE [GroupType] ( [Id] INT PRIMARY KEY );
CREATE TABLE [Device] ( [Id] INT PRIMARY KEY );
CREATE TABLE [BlockType] ( [Id] INT PRIMARY KEY, [Guid] UNIQUEIDENTIFIER );
CREATE TABLE [Attribute] ( [Id] INT PRIMARY KEY, [Guid] UNIQUEIDENTIFIER DEFAULT NEWID(), [FieldTypeId] INT NOT NULL, [EntityTypeId] INT, [EntityTypeQualifierColumn] NVARCHAR(50), [EntityTypeQualifierValue] NVARCHAR(200), [Key] NVARCHAR(100) NOT NULL, [Name] NVARCHAR(100) NOT NULL DEFAULT 'Name', [DefaultValue] NVARCHAR(MAX), [DefaultPersistedTextValue] NVARCHAR(MAX), [IsDefaultPersistedValueDirty] BIT NOT NULL DEFAULT 0 );
CREATE TABLE [AttributeValue] ( [Id] INT IDENTITY PRIMARY KEY, [AttributeId] INT NOT NULL, [Value] NVARCHAR(MAX), [PersistedTextValue] NVARCHAR(MAX), [IsPersistedValueDirty] BIT NOT NULL DEFAULT 0 );
CREATE TABLE [AttributeValueHistorical] ( [Id] INT IDENTITY PRIMARY KEY, [AttributeValueId] INT NOT NULL, [Value] NVARCHAR(MAX), [ValueFormatted] NVARCHAR(MAX) );
CREATE TABLE [NoteType] ( [Id] INT PRIMARY KEY, [FormatType] INT NOT NULL );
CREATE TABLE [Note] ( [Id] INT IDENTITY PRIMARY KEY, [NoteTypeId] INT NOT NULL, [Text] NVARCHAR(MAX) );
CREATE TABLE [PersonAlias] ( [Id] INT PRIMARY KEY );
INSERT INTO [FieldType] VALUES ( 1, 'Text', NEWID() ), ( 2, 'Encrypted Text', '36167F3E-8CB2-44F9-9022-102F171FBC9A' );
INSERT INTO [EntityType] VALUES ( 1, 'Rock.Model.Person' ), ( 2, 'Rock.Model.ServiceJob' ), ( 3, 'Rock.Model.Block' );
INSERT INTO [BlockType] VALUES ( 1, '85A9DDF0-D199-4D7B-887C-9AE8B3508444' );
INSERT INTO [Device] VALUES ( 7 );";

        // The dot and the space catch SQL that uses the name without quoting it.
        private readonly string _database = $"KeyRotatorTest.1 {Guid.NewGuid():N}";

        public TestSite( string rockVersion = "17.14.1" )
        {
            Folder = Path.Combine( Path.GetTempPath(), _database );

            Execute( "master", $"CREATE DATABASE [{_database}]" );
            Execute( Schema );
            Directory.CreateDirectory( Path.Combine( Folder, "bin" ) );
            CreateVersionFile( rockVersion );
            File.WriteAllText( Path.Combine( Folder, "web.config" ), $@"<?xml version=""1.0""?>
<configuration>
  <connectionStrings configSource=""web.ConnectionStrings.config"" />
  <appSettings>
    <add key=""DataEncryptionKey"" value=""{SecurityElement.Escape( CurrentKeyText )}"" />
    <add key=""OldDataEncryptionKey"" value=""{SecurityElement.Escape( OldKeyText )}"" />
  </appSettings>
</configuration>" );
            SaveConnectionString( ConnectionString );
        }

        public const string CurrentKeyText = "made-up \"current\" key";

        public const string OldKeyText = "made-up old key";

        public string Folder { get; }

        public string ConnectionString => SqlServerContainer.GetConnectionString( _database );

        public static string Encrypt( string text, string key = CurrentKeyText, EncryptionFormat format = EncryptionFormat.V1 ) => NormalEncryption.Encrypt( Encoding.UTF8.GetBytes( text ), new RockKey( key ), format );

        public void Execute( string sql, params object[] values ) => Execute( _database, sql, values );

        /// <summary>
        /// Gives the website a login that can read everything and change nothing.
        /// </summary>
        public void UseReadOnlyLogin()
        {
            const string Password = "Made-up-password-1";

            Execute( $"CREATE LOGIN [{_database}] WITH PASSWORD = '{Password}'; CREATE USER [{_database}] FOR LOGIN [{_database}]; ALTER ROLE [db_datareader] ADD MEMBER [{_database}]" );
            SaveConnectionString( new SqlConnectionStringBuilder( ConnectionString ) { IntegratedSecurity = false, UserID = _database, Password = Password }.ConnectionString );
        }

        public void Dispose()
        {
            if ( !SqlServerContainer.IsTemporary )
            {
                Execute( "master", $"ALTER DATABASE [{_database}] SET SINGLE_USER WITH ROLLBACK IMMEDIATE; DROP DATABASE [{_database}]; IF SUSER_ID( '{_database}' ) IS NOT NULL DROP LOGIN [{_database}]" );
            }

            Directory.Delete( Folder, true );
        }

        public T GetValue<T>( string sql )
        {
            using ( var connection = new SqlConnection( ConnectionString ) )
            using ( var command = new SqlCommand( sql, connection ) )
            {
                connection.Open();
                return ( T ) command.ExecuteScalar();
            }
        }

        /// <param name="values">Used in the SQL as @0, @1 and so on.</param>
        private static void Execute( string database, string sql, params object[] values )
        {
            using ( var connection = new SqlConnection( SqlServerContainer.GetConnectionString( database ) ) )
            using ( var command = new SqlCommand( sql, connection ) )
            {
                command.Parameters.AddRange( values.Select( ( v, i ) => new SqlParameter( $"@{i}", v ) ).ToArray() );
                connection.Open();
                command.ExecuteNonQuery();
            }
        }

        private void SaveConnectionString( string connectionString )
        {
            File.WriteAllText( Path.Combine( Folder, "web.ConnectionStrings.config" ), $@"<connectionStrings><add name=""RockContext"" connectionString=""{SecurityElement.Escape( connectionString )}"" /></connectionStrings>" );
        }

        private void CreateVersionFile( string version )
        {
            using ( var provider = new CSharpCodeProvider() )
            {
                var parameters = new CompilerParameters { OutputAssembly = Path.Combine( Folder, "bin", "Rock.Version.dll" ) };
                var result = provider.CompileAssemblyFromSource( parameters, $"[assembly: System.Reflection.AssemblyFileVersion( \"{version}\" )]" );

                Assert.IsFalse( result.Errors.HasErrors, "The made-up Rock.Version.dll didn't compile." );
            }
        }
    }
}
