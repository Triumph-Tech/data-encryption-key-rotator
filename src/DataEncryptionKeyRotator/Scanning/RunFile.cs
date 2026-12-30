using System;
using System.Collections.Generic;
using System.IO;

using DataEncryptionKeyRotator.Site;

using Newtonsoft.Json;

namespace DataEncryptionKeyRotator.Scanning
{
    /// <summary>
    /// The decisions a scan made, for one database. It never contains keys or values from the database.
    /// </summary>
    internal sealed class RunFile
    {
        [JsonProperty( Required = Required.Always )]
        public string RockVersion { get; set; }

        [JsonProperty( Required = Required.Always )]
        public string Profile { get; set; }

        [JsonProperty( Required = Required.Always )]
        public string Database { get; set; }

        [JsonProperty( Required = Required.Always )]
        public DateTime FullScanUtc { get; set; }

        [JsonProperty( Required = Required.Always )]
        public DateTime ScanUtc { get; set; }

        [JsonProperty( Required = Required.Always )]
        public List<RunLocation> Locations { get; set; } = new List<RunLocation>();

        /// <summary>
        /// Encrypted data the tool found but can't convert.
        /// </summary>
        [JsonProperty( Required = Required.Always )]
        public List<ManualWork> ManualWork { get; set; } = new List<ManualWork>();

        /// <summary>
        /// Every column searched so far, so a quick scan knows which ones are new.
        /// </summary>
        [JsonProperty( Required = Required.Always )]
        public List<string> SearchedColumns { get; set; } = new List<string>();

        public static RunFile Load( string path )
        {
            try
            {
                return JsonConvert.DeserializeObject<RunFile>( File.ReadAllText( path ), ToolJson.Settings ) ?? throw new JsonException( "it is empty" );
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException || ex is JsonException )
            {
                throw new ToolException( $"The run file {path} can't be read: {ex.Message}" );
            }
        }

        /// <summary>
        /// Saves a new file. An existing one is never replaced.
        /// </summary>
        public void Save( string path )
        {
            using ( var stream = new FileStream( path, FileMode.CreateNew ) )
            using ( var writer = new StreamWriter( stream ) )
            {
                writer.Write( JsonConvert.SerializeObject( this, ToolJson.Settings ) );
            }
        }
    }

    internal enum LocationAction
    {
        Convert,
        Ignore
    }

    internal sealed class RunLocation
    {
        [JsonProperty( Required = Required.Always )]
        public string Name { get; set; }

        [JsonProperty( Required = Required.Always )]
        public LocationAction Action { get; set; }

        [JsonProperty( Required = Required.Always )]
        public long ExpectedCount { get; set; }

        /// <summary>
        /// Set only for a location that isn't in the profile.
        /// </summary>
        public UnknownColumn Unknown { get; set; }
    }

    internal sealed class ManualWork
    {
        [JsonProperty( Required = Required.Always )]
        public string Name { get; set; }

        [JsonProperty( Required = Required.Always )]
        public long Count { get; set; }

        [JsonProperty( Required = Required.Always )]
        public string Reason { get; set; }
    }

    /// <summary>
    /// Where unknown encrypted data was found. For attribute values this is one attribute, because each may need a different answer.
    /// </summary>
    internal sealed class UnknownColumn
    {
        [JsonProperty( Required = Required.Always )]
        public string Schema { get; set; }

        [JsonProperty( Required = Required.Always )]
        public string Table { get; set; }

        [JsonProperty( Required = Required.Always )]
        public string Column { get; set; }

        public int? AttributeId { get; set; }

        [JsonIgnore]
        public string Name => new TextColumn( Schema, Table, Column ).Name + ( AttributeId.HasValue ? $", attribute {AttributeId}" : string.Empty );
    }
}
