using System.Collections.Generic;
using System.Linq;

namespace DataEncryptionKeyRotator.Profiles
{
    /// <summary>
    /// What the tool converts on one major version of Rock.
    /// </summary>
    internal sealed class Profile
    {
        private static readonly Profile[] _all = CreateAll();

        public Profile( string name, IReadOnlyList<string> releases, IReadOnlyList<Location> locations, IReadOnlyList<SkippedColumns> skipped )
        {
            Name = name;
            Releases = releases;
            Locations = locations;
            Skipped = skipped;
        }

        public string Name { get; }

        /// <summary>
        /// The exact releases that have been validated.
        /// </summary>
        public IReadOnlyList<string> Releases { get; }

        public IReadOnlyList<Location> Locations { get; }

        /// <summary>
        /// Rock's own columns that aren't searched for unknown data.
        /// </summary>
        public IReadOnlyList<SkippedColumns> Skipped { get; }

        public static IEnumerable<string> SupportedReleases => _all.SelectMany( p => p.Releases );

        private static Profile[] CreateAll()
        {
            var v17 = V17Profile.Create();
            var v18 = V18Profile.Create( v17 );

            return new[] { v17, v18, V19Profile.Create( v18 ) };
        }

        public static Profile For( string release )
        {
            return _all.SingleOrDefault( p => p.Releases.Contains( release ) )
                ?? throw new ToolException( $"Rock {release} hasn't been validated with this tool, so it can't be used on this site. Supported releases: {string.Join( ", ", SupportedReleases )}. See docs/validating-a-release.md." );
        }
    }

    /// <summary>
    /// Columns of one Rock table that nothing decrypts, and that can be very large.
    /// </summary>
    internal sealed class SkippedColumns
    {
        public SkippedColumns( string reason, string table, params string[] columns )
        {
            Reason = reason;
            Names = columns.Select( c => $"{table}.{c}" ).ToList();
        }

        public string Reason { get; }

        public IReadOnlyList<string> Names { get; }
    }
}
