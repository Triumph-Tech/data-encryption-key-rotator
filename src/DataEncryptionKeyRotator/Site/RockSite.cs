using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Text;
using System.Xml;
using System.Xml.Linq;

using DataEncryptionKeyRotator.Crypto;

namespace DataEncryptionKeyRotator.Site
{
    /// <summary>
    /// What the tool reads from a Rock website folder. Nothing here changes the folder.
    /// </summary>
    internal sealed class RockSite
    {
        private const string CurrentKeySetting = "DataEncryptionKey";

        private const string OldKeySetting = "OldDataEncryptionKey";

        private RockSite( string version, string connectionString, IReadOnlyList<RockKey> keys )
        {
            Version = version;
            ConnectionString = connectionString;
            Keys = keys;
        }

        /// <summary>
        /// The exact installed release, such as 17.14.1.
        /// </summary>
        public string Version { get; }

        public string ConnectionString { get; }

        /// <summary>
        /// The current key, then each old key.
        /// </summary>
        public IReadOnlyList<RockKey> Keys { get; }

        /// <summary>
        /// Identifies every key together, in order, without revealing them.
        /// </summary>
        public string KeysFingerprint => Sha256.GetHex( Encoding.ASCII.GetBytes( string.Join( ",", Keys.Select( k => k.Fingerprint ) ) ) );

        /// <summary>
        /// Whether this is the current key and there are no old ones.
        /// </summary>
        public bool HasOnlyKey( string fingerprint ) => Keys.Count == 1 && Keys[0].Fingerprint == fingerprint;

        public static RockSite Load( string folder )
        {
            var config = LoadXml( Path.Combine( folder, "web.config" ) );

            return new RockSite( ReadVersion( folder ), ReadConnectionString( folder, config ), ReadKeys( folder, config ) );
        }

        private static string ReadVersion( string folder )
        {
            var path = Path.Combine( folder, "bin", "Rock.Version.dll" );
            var version = File.Exists( path ) ? FileVersionInfo.GetVersionInfo( path ).FileVersion : null;

            if ( string.IsNullOrWhiteSpace( version ) )
            {
                throw new ToolException( $"The installed Rock release can't be read from {path}." );
            }

            return version;
        }

        private static string ReadConnectionString( string folder, XElement config )
        {
            var section = config.Element( "connectionStrings" );
            var source = ( string ) section?.Attribute( "configSource" );

            if ( source != null )
            {
                section = LoadXml( Path.Combine( folder, source ) );
            }

            ThrowIfProtected( section );

            var connectionString = ( string ) section?
                .Elements( "add" )
                .LastOrDefault( e => ( string ) e.Attribute( "name" ) == "RockContext" )?
                .Attribute( "connectionString" );

            if ( string.IsNullOrWhiteSpace( connectionString ) )
            {
                throw new ToolException( "The RockContext connection string wasn't found in web.config." );
            }

            return connectionString;
        }

        private static IReadOnlyList<RockKey> ReadKeys( string folder, XElement config )
        {
            var section = config.Element( "appSettings" );

            ThrowIfProtected( section );
            ThrowIfOverridden( folder, section );

            string Read( string name ) => ( string ) section?
                .Elements( "add" )
                .LastOrDefault( e => string.Equals( ( string ) e.Attribute( "key" ), name, StringComparison.OrdinalIgnoreCase ) )?
                .Attribute( "value" );

            var current = Read( CurrentKeySetting );

            if ( string.IsNullOrWhiteSpace( current ) )
            {
                throw new ToolException( $"{CurrentKeySetting} must be directly in web.config, but it wasn't found there." );
            }

            var keys = new List<RockKey> { new RockKey( current ) };

            // Rock stops at the first gap in the numbering.
            for ( var i = 0; ; i++ )
            {
                var old = Read( i == 0 ? OldKeySetting : OldKeySetting + i );

                if ( string.IsNullOrWhiteSpace( old ) )
                {
                    return keys;
                }

                keys.Add( new RockKey( old ) );
            }
        }

        private static void ThrowIfProtected( XElement section )
        {
            if ( section?.Attribute( "configProtectionProvider" ) != null )
            {
                throw new ToolException( $"The {section.Name.LocalName} section of web.config is encrypted. The tool can't read it." );
            }
        }

        /// <summary>
        /// Settings in a separate file replace the ones in <c>web.config</c>, so changing the key there would do nothing.
        /// </summary>
        private static void ThrowIfOverridden( string folder, XElement section )
        {
            var fileName = ( string ) section?.Attribute( "file" );
            var path = string.IsNullOrEmpty( fileName ) ? null : Path.Combine( folder, fileName );

            if ( path != null && File.Exists( path ) && LoadXml( path ).Elements( "add" ).Any( e => ( ( string ) e.Attribute( "key" ) ?? string.Empty ).IndexOf( CurrentKeySetting, StringComparison.OrdinalIgnoreCase ) >= 0 ) )
            {
                throw new ToolException( $"{fileName} also sets {CurrentKeySetting}. It must be only in web.config." );
            }
        }

        private static XElement LoadXml( string path )
        {
            try
            {
                return XDocument.Load( path ).Root;
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                throw new ToolException( $"{path} can't be opened: {ex.Message}" );
            }
            catch ( XmlException )
            {
                // The XML error can quote the file, which contains keys.
                throw new ToolException( $"{path} isn't valid XML." );
            }
        }
    }
}
