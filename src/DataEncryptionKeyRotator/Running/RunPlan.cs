using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Scanning;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// The locations a run file says to convert, after confirming that it belongs to this site.
    /// </summary>
    internal static class RunPlan
    {
        private const string ScanAgain = "Do a quick scan to make a new run file.";

        public static IReadOnlyList<(RowSource Source, long ExpectedCount)> Create( RunFile runFile, RockSite site, Profile profile, RunDatabase database )
        {
            if ( runFile.RockVersion != site.Version || runFile.Profile != profile.Name )
            {
                throw new ToolException( $"The run file is for Rock {runFile.RockVersion}, but this site is {site.Version}. Do a full scan." );
            }

            if ( runFile.Database != database.Name )
            {
                throw new ToolException( $"The run file is for the database {runFile.Database}, but this site uses {database.Name}. {ScanAgain}" );
            }

            var known = runFile.Locations.Where( l => l.Unknown == null ).ToList();

            if ( known.Any( l => l.Action != LocationAction.Convert ) || !known.Select( l => l.Name ).OrderBy( n => n ).SequenceEqual( profile.Locations.Select( l => l.Name ).OrderBy( n => n ) ) )
            {
                throw new ToolException( $"The known locations in the run file don't match this version of the tool. {ScanAgain}" );
            }

            var tables = database.GetTextTables( profile );

            return runFile.Locations
                .Where( l => l.Action == LocationAction.Convert )
                .Select( l => (l.Unknown == null ? RowSource.ForKnown( profile.Locations.Single( p => p.Name == l.Name ) ) : GetUnknownSource( l, tables, profile ), l.ExpectedCount) )
                .ToList();
        }

        private static RowSource GetUnknownSource( RunLocation location, IReadOnlyList<TextTable> tables, Profile profile )
        {
            var unknown = location.Unknown;
            var table = tables.SingleOrDefault( t => t.Schema == unknown.Schema && t.Name == unknown.Table && t.Columns.Any( c => c.Column == unknown.Column ) );

            if ( table?.IdColumn == null )
            {
                throw new ToolException( $"{location.Name} no longer exists, or no longer has a single whole-number primary key. {ScanAgain}" );
            }

            return RowSource.ForUnknown( unknown, table.IdColumn, profile.Locations );
        }
    }
}
