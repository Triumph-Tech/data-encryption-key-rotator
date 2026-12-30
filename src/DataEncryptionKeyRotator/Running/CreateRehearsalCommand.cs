using System;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml.Linq;

using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Creates a small stand-in for the website folder that uses a copy of the database, so every other command can be rehearsed on it.
    /// </summary>
    internal sealed class CreateRehearsalCommand
    {
        private readonly TextReader _input;

        private readonly TextWriter _output;

        private readonly Func<string> _readSecret;

        /// <param name="readSecret">Reads a line without showing it.</param>
        public CreateRehearsalCommand( TextReader input, TextWriter output, Func<string> readSecret )
        {
            _input = input;
            _output = output;
            _readSecret = readSecret;
        }

        /// <param name="database">The copy's name, if it is on the same server with the same login. Otherwise <c>null</c>, to ask for a connection string.</param>
        /// <returns>0 if the folder was created, or 1 if it wasn't.</returns>
        public int Run( string rockFolder, string folder, string database )
        {
            ConfirmFolder( folder, rockFolder );

            var site = RockSite.Load( rockFolder );
            var connectionString = database == null ? AskForConnectionString() : UseDatabase( site.ConnectionString, database );

            using ( var copy = Open( connectionString ) )
            {
                if ( !ConfirmIsCopy( site, copy ) )
                {
                    _output.WriteLine( "Stopped. Nothing was created." );
                    return 1;
                }

                Create( rockFolder, folder, connectionString );

                _output.WriteLine( $"Created {folder}, which uses the database {copy.Name}." );
            }

            _output.WriteLine( $"Use --rock \"{folder}\" with every other command to rehearse." );
            _output.WriteLine( "It contains the site's real keys and a database password. Securely delete it after the rehearsal." );

            return 0;
        }

        private static void ConfirmFolder( string folder, string rockFolder )
        {
            var website = Path.GetFullPath( rockFolder ).TrimEnd( '\\' ) + "\\";

            if ( ( Path.GetFullPath( folder ).TrimEnd( '\\' ) + "\\" ).StartsWith( website, StringComparison.OrdinalIgnoreCase ) )
            {
                throw new ToolException( "The rehearsal folder must be outside the website folder." );
            }

            if ( File.Exists( folder ) || ( Directory.Exists( folder ) && Directory.EnumerateFileSystemEntries( folder ).Any() ) )
            {
                throw new ToolException( $"{folder} already exists and isn't empty. Choose a new folder." );
            }
        }

        private string AskForConnectionString()
        {
            _output.WriteLine( "Paste the connection string for the copy of the database, then press Enter. It won't be shown." );

            var connectionString = _readSecret()?.Trim();

            if ( string.IsNullOrEmpty( connectionString ) )
            {
                throw new ToolException( "No connection string was entered. Nothing was created." );
            }

            return UseDatabase( connectionString, null );
        }

        private static string UseDatabase( string connectionString, string database )
        {
            SqlConnectionStringBuilder builder;

            try
            {
                builder = new SqlConnectionStringBuilder( connectionString );
            }
            catch ( Exception ex ) when ( ex is ArgumentException || ex is FormatException )
            {
                // The error can quote part of the connection string.
                throw new ToolException( "That isn't a connection string this tool can use. Paste only the text between the quotes of connectionString." );
            }

            if ( database != null )
            {
                builder.InitialCatalog = database;
            }

            if ( string.IsNullOrWhiteSpace( builder.InitialCatalog ) )
            {
                throw new ToolException( "The connection string must name the database, such as Initial Catalog=RockRehearsal." );
            }

            return builder.ConnectionString;
        }

        private static RunDatabase Open( string connectionString )
        {
            try
            {
                return new RunDatabase( connectionString );
            }
            catch ( SqlException ex )
            {
                throw new ToolException( $"The copy of the database can't be opened: {ex.Message}" );
            }
        }

        /// <summary>
        /// Confirms that this isn't the site's real database. Different server names can lead to the same one, so names aren't compared.
        /// </summary>
        private bool ConfirmIsCopy( RockSite site, RunDatabase copy )
        {
            RunDatabase real;

            try
            {
                real = new RunDatabase( site.ConnectionString );
            }
            catch ( SqlException )
            {
                _output.WriteLine( "WARNING: The site's real database can't be opened from here, so the tool can't tell whether this is the same one." );

                return Prompt.Confirm( _input, _output, $"Are you sure that {copy.Name} is a copy that can be changed?" );
            }

            using ( real )
            {
                real.LockOutOtherCopies();

                // The lock belongs to one database, so it blocks this only if both are the same.
                if ( !copy.TryLockOutOtherCopies() )
                {
                    throw new ToolException( "That is the site's real database, not a copy. Nothing was created." );
                }

                return true;
            }
        }

        private static void Create( string rockFolder, string folder, string connectionString )
        {
            var config = XDocument.Load( Path.Combine( rockFolder, "web.config" ), LoadOptions.PreserveWhitespace );
            var section = config.Root.Element( "connectionStrings" );
            var isSeparateFile = section.Attribute( "configSource" ) != null;

            // Other connection strings are left out, because the tool doesn't need them.
            var replacement = new XElement(
                "connectionStrings",
                new XElement( "add", new XAttribute( "name", "RockContext" ), new XAttribute( "connectionString", connectionString ), new XAttribute( "providerName", "System.Data.SqlClient" ) ) );

            Directory.CreateDirectory( Path.Combine( folder, "bin" ) );
            File.Copy( Path.Combine( rockFolder, "bin", "Rock.Version.dll" ), Path.Combine( folder, "bin", "Rock.Version.dll" ) );

            if ( isSeparateFile )
            {
                var path = Path.Combine( folder, ( string ) section.Attribute( "configSource" ) );

                Directory.CreateDirectory( Path.GetDirectoryName( path ) );
                PrivateFile.Create( path, Encoding.UTF8.GetBytes( replacement.ToString() ) );

                // An exact copy, so the rehearsal also shows whether the real file can be updated.
                PrivateFile.Create( Path.Combine( folder, "web.config" ), File.ReadAllBytes( Path.Combine( rockFolder, "web.config" ) ) );
                return;
            }

            section.ReplaceWith( replacement );
            PrivateFile.Create( Path.Combine( folder, "web.config" ), Encoding.UTF8.GetBytes( "<?xml version=\"1.0\" encoding=\"utf-8\"?>\r\n" + config.ToString( SaveOptions.DisableFormatting ) ) );
        }
    }
}
