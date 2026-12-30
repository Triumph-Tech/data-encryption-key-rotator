using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using DataEncryptionKeyRotator.Site;

using Newtonsoft.Json;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// The totals from a dry run. A real run uses them to show what the last dry run found.
    /// </summary>
    internal sealed class DryRunResult
    {
        public const string FileExtension = ".dry-run.json";

        public string RockVersion { get; set; }

        public string Database { get; set; }

        public DateTime StartedUtc { get; set; }

        public DateTime FinishedUtc { get; set; }

        public long ProblemCount => Locations.Sum( l => l.Problems );

        public List<string> MissingPermissions { get; } = new List<string>();

        public List<string> Triggers { get; } = new List<string>();

        public List<DryRunLocation> Locations { get; } = new List<DryRunLocation>();

        /// <summary>
        /// Gets the newest results in a folder for one database and release, or <c>null</c> if there aren't any.
        /// </summary>
        public static DryRunResult FindLatest( string folder, string database, string rockVersion )
        {
            return Directory.GetFiles( folder, "*" + FileExtension )
                .Select( TryLoad )
                .Where( r => r?.Database == database && r.RockVersion == rockVersion )
                .OrderByDescending( r => r.FinishedUtc )
                .FirstOrDefault();
        }

        private static DryRunResult TryLoad( string path )
        {
            try
            {
                return JsonConvert.DeserializeObject<DryRunResult>( File.ReadAllText( path ), ToolJson.Settings );
            }
            catch ( JsonException )
            {
                return null;
            }
        }

        public void Save( string path ) => File.WriteAllText( path, JsonConvert.SerializeObject( this, ToolJson.Settings ) );
    }

    internal sealed class DryRunLocation
    {
        public string Name { get; set; }

        public long Converted { get; set; }

        public long PlainText { get; set; }

        public long Problems { get; set; }

        public double Seconds { get; set; }

        [JsonIgnore]
        public long Rows => Converted + PlainText + Problems;
    }
}
