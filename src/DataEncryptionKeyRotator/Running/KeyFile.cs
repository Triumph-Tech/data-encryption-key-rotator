using System;
using System.IO;
using System.Text;

using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Site;

using Newtonsoft.Json;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// The new key, saved before any data changes. Losing it afterward means restoring the backup.
    /// </summary>
    internal sealed class KeyFile
    {
        [JsonProperty( Required = Required.Always )]
        public string Database { get; set; }

        [JsonProperty( Required = Required.Always )]
        public DateTime CreatedUtc { get; set; }

        [JsonProperty( Required = Required.Always )]
        public string DataEncryptionKey { get; set; }

        public static KeyFile Create( string path, string database )
        {
            var keyFile = new KeyFile { Database = database, CreatedUtc = DateTime.UtcNow, DataEncryptionKey = RockKey.CreateKeyText() };

            PrivateFile.Create( path, Encoding.UTF8.GetBytes( JsonConvert.SerializeObject( keyFile, ToolJson.Settings ) ) );

            return Load( path );
        }

        /// <summary>
        /// Stops if the key file isn't, or wouldn't be, in an existing folder outside the website.
        /// </summary>
        public static void ConfirmLocation( string path, string rockFolder )
        {
            var website = Path.GetFullPath( rockFolder ).TrimEnd( '\\' ) + "\\";
            var folder = Path.GetDirectoryName( Path.GetFullPath( path ) );

            if ( ( folder + "\\" ).StartsWith( website, StringComparison.OrdinalIgnoreCase ) )
            {
                throw new ToolException( "The key file must be outside the website folder." );
            }

            if ( !Directory.Exists( folder ) )
            {
                throw new ToolException( $"The folder {folder} doesn't exist." );
            }
        }

        /// <summary>
        /// Gets where to save the original <c>web.config</c>, which is beside the key file.
        /// </summary>
        public static string GetConfigBackupPath( string path )
        {
            return Path.Combine( Path.GetDirectoryName( Path.GetFullPath( path ) ), $"web.config.{DateTime.UtcNow:yyyyMMdd-HHmmss}.backup" );
        }

        public static KeyFile Load( string path )
        {
            try
            {
                var keyFile = JsonConvert.DeserializeObject<KeyFile>( File.ReadAllText( path ), ToolJson.Settings );

                if ( !string.IsNullOrWhiteSpace( keyFile?.DataEncryptionKey ) )
                {
                    return keyFile;
                }
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                throw new ToolException( $"The key file {path} can't be opened: {ex.Message}" );
            }
            catch ( JsonException )
            {
                // The JSON error can quote the file, which contains the key.
            }

            throw new ToolException( $"{path} isn't a key file made by this tool." );
        }
    }
}
