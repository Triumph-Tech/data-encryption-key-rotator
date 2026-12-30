using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Scanning
{
    internal sealed class ScanOptions
    {
        public string RockFolder { get; set; }

        public string RunFilePath { get; set; }

        /// <summary>
        /// The earlier run file for a quick scan, or <c>null</c> for a full scan.
        /// </summary>
        public string EarlierRunFilePath { get; set; }

        public static ScanOptions Parse( string[] args )
        {
            var values = new Arguments( args, "--rock", "--run-file", "--from" );

            return new ScanOptions
            {
                RockFolder = values.GetRequired( "--rock" ),
                RunFilePath = values.GetRequired( "--run-file" ),
                EarlierRunFilePath = values.Get( "--from" )
            };
        }
    }

    /// <summary>
    /// Finds the data to convert, asks about anything unknown, and writes the run file.
    /// </summary>
    internal sealed class ScanCommand
    {
        private const int SampleCount = 5;

        private static readonly TimeSpan _fullScanWarningAge = TimeSpan.FromDays( 7 );

        // Only used to suggest an answer. A person always decides.
        private static readonly string[] _logWords = { "Log", "History", "Interaction", "Communication", "Audit" };

        private readonly TextReader _input;

        private readonly TextWriter _output;

        public ScanCommand( TextReader input, TextWriter output )
        {
            _input = input;
            _output = output;
        }

        public int Run( ScanOptions options )
        {
            if ( File.Exists( options.RunFilePath ) )
            {
                throw new ToolException( $"{options.RunFilePath} already exists. Choose a new name, because run files are never replaced." );
            }

            if ( !Directory.Exists( Path.GetDirectoryName( Path.GetFullPath( options.RunFilePath ) ) ) )
            {
                throw new ToolException( $"The folder for {options.RunFilePath} doesn't exist." );
            }

            var earlier = options.EarlierRunFilePath == null ? null : RunFile.Load( options.EarlierRunFilePath );
            var site = RockSite.Load( options.RockFolder );
            var profile = Profile.For( site.Version );

            if ( earlier != null && earlier.RockVersion != site.Version )
            {
                throw new ToolException( $"The earlier run file is for Rock {earlier.RockVersion}, but this site is {site.Version}. Do a full scan." );
            }

            using ( var database = new ScanDatabase( site.ConnectionString ) )
            {
                database.ConfirmAllTablesAreVisible();
                database.ConfirmLocations( profile.Locations );

                var now = DateTime.UtcNow;
                var runFile = new RunFile
                {
                    RockVersion = site.Version,
                    Profile = profile.Name,
                    Database = database.Name,
                    ScanUtc = now,
                    FullScanUtc = earlier?.FullScanUtc ?? now
                };

                _output.WriteLine( $"Rock {site.Version}, database {runFile.Database}, {site.Keys.Count} {( site.Keys.Count == 1 ? "key" : "keys" )} in web.config" );
                WarnIfOld( earlier, now );
                AddKnown( runFile, profile, database );
                AddEarlierAnswers( runFile, earlier, profile, database );

                var found = Search( runFile, earlier, profile, database, site.Keys );

                AddManualWork( runFile, earlier, found );

                if ( !AskAboutUnknown( runFile, found, profile, database ) )
                {
                    _output.WriteLine();
                    _output.WriteLine( "Stopped before every question was answered. No run file was written." );
                    return 1;
                }

                runFile.Save( options.RunFilePath );
            }

            _output.WriteLine();
            _output.WriteLine( $"Saved {options.RunFilePath}" );
            return 0;
        }

        private void WarnIfOld( RunFile earlier, DateTime now )
        {
            if ( earlier == null )
            {
                return;
            }

            var age = now - earlier.FullScanUtc;

            _output.WriteLine( $"Quick scan. The last full scan was {age.TotalDays:0.0} days ago." );

            if ( age > _fullScanWarningAge )
            {
                _output.WriteLine( $"WARNING: That is more than {_fullScanWarningAge.TotalDays:0} days. A quick scan can miss encrypted data added since then, so consider a new full scan." );
            }
        }

        private void AddKnown( RunFile runFile, Profile profile, ScanDatabase database )
        {
            _output.WriteLine();
            _output.WriteLine( "Known locations, which are always converted:" );

            foreach ( var location in profile.Locations )
            {
                var count = database.CountRows( RowSource.ForKnown( location ) );

                runFile.Locations.Add( new RunLocation { Name = location.Name, Action = LocationAction.Convert, ExpectedCount = count } );
                _output.WriteLine( $"  {count,10:N0}  {location.Name}" );
            }
        }

        private void AddEarlierAnswers( RunFile runFile, RunFile earlier, Profile profile, ScanDatabase database )
        {
            var tables = database.GetTextTables( profile );
            var columns = new HashSet<string>( tables.SelectMany( t => t.Columns ).Select( c => c.Name ) );
            var unknown = earlier?.Locations.Where( l => l.Unknown != null ).ToList() ?? new List<RunLocation>();

            if ( unknown.Count == 0 )
            {
                return;
            }

            _output.WriteLine();
            _output.WriteLine( "Answers from the earlier run file:" );

            foreach ( var location in unknown )
            {
                if ( !columns.Contains( new TextColumn( location.Unknown.Schema, location.Unknown.Table, location.Unknown.Column ).Name ) )
                {
                    _output.WriteLine( $"  {location.Name} no longer exists or is no longer searched, so it was left out." );
                    continue;
                }

                var count = database.CountRows( RowSource.ForUnknown( location.Unknown, null, profile.Locations ) );

                runFile.Locations.Add( new RunLocation { Name = location.Name, Action = location.Action, ExpectedCount = count, Unknown = location.Unknown } );
                _output.WriteLine( $"  {count,10:N0}  {location.Name}: {location.Action.ToString().ToLowerInvariant()}" );
            }
        }

        private List<Finding> Search( RunFile runFile, RunFile earlier, Profile profile, ScanDatabase database, IReadOnlyList<RockKey> keys )
        {
            var searched = new HashSet<string>( earlier?.SearchedColumns ?? Enumerable.Empty<string>() );
            var findings = new Dictionary<string, Finding>();
            var tables = database.GetTextTables( profile );

            runFile.SearchedColumns = tables.SelectMany( t => t.Columns ).Select( c => c.Name ).ToList();

            var toSearch = tables
                .Where( t => t.Columns.Any( c => !searched.Contains( c.Name ) ) )
                .Select( t => new TextTable( t.Columns.Where( c => !searched.Contains( c.Name ) ), t.IdColumn ) )
                .ToList();

            _output.WriteLine();
            _output.WriteLine( "Not searched, because they can be very large and have nothing to convert:" );

            foreach ( var skipped in profile.Skipped )
            {
                _output.WriteLine( $"  {string.Join( ", ", skipped.Names )}: {skipped.Reason}" );
            }

            _output.WriteLine();

            if ( toSearch.Count == 0 )
            {
                _output.WriteLine( "No new text columns to search." );
                return new List<Finding>();
            }

            _output.WriteLine( $"Searching {toSearch.Sum( t => t.Columns.Count ):N0} {( earlier == null ? "text" : "new text" )} columns in {toSearch.Count:N0} tables. This can take a while." );

            using ( var progress = new ProgressLine( _output ) )
            {
                for ( var i = 0; i < toSearch.Count; i++ )
                {
                    progress.ShowStep( $"Searching table {i + 1:N0} of {toSearch.Count:N0}: {toSearch[i].Schema}.{toSearch[i].Name}" );
                    SearchTable( toSearch[i], profile, database, keys, findings );
                }
            }

            return findings.Values.ToList();
        }

        private static void SearchTable( TextTable table, Profile profile, ScanDatabase database, IReadOnlyList<RockKey> keys, Dictionary<string, Finding> findings )
        {
            foreach ( var match in database.FindPrefix( table, profile.Locations ) )
            {
                if ( !findings.TryGetValue( match.Column.Name, out var finding ) )
                {
                    finding = new Finding( match.Column, table.IdColumn != null );
                    findings.Add( match.Column.Name, finding );
                }

                finding.Add( ValueClassifier.Classify( match.Value, keys ), match.RowId );
            }
        }

        private void AddManualWork( RunFile runFile, RunFile earlier, List<Finding> findings )
        {
            if ( earlier != null )
            {
                runFile.ManualWork.AddRange( earlier.ManualWork );
            }

            foreach ( var finding in findings )
            {
                void Add( ValueMatch match, string reason )
                {
                    if ( finding.Count( match ) > 0 )
                    {
                        runFile.ManualWork.Add( new ManualWork { Name = finding.Column.Name, Count = finding.Count( match ), Reason = reason } );
                    }
                }

                if ( !finding.CanConvert )
                {
                    Add( ValueMatch.Encrypted, "The table doesn't have a single whole-number primary key" );
                }

                Add( ValueMatch.InsideText, "Encrypted value inside longer text" );
                Add( ValueMatch.ForPurpose, "Looks encrypted for a purpose the tool doesn't know" );
            }

            if ( runFile.ManualWork.Any() )
            {
                _output.WriteLine();
                _output.WriteLine( "The tool CAN'T convert these. If anything still reads them, they need to be fixed by hand:" );
                runFile.ManualWork.ForEach( m => _output.WriteLine( $"  {m.Count,10:N0}  {m.Name}: {m.Reason}" ) );
            }

            var harmless = findings.Where( f => f.Count( ValueMatch.NotDecrypted ) > 0 ).ToList();

            if ( harmless.Any() )
            {
                _output.WriteLine();
                _output.WriteLine( "These contain the encryption prefix, but no key decrypts them. They are probably harmless:" );
                harmless.ForEach( f => _output.WriteLine( $"  {f.Count( ValueMatch.NotDecrypted ),10:N0}  {f.Column.Name}" ) );
            }
        }

        /// <returns><c>false</c> if the operator stopped before answering everything.</returns>
        private bool AskAboutUnknown( RunFile runFile, List<Finding> findings, Profile profile, ScanDatabase database )
        {
            var questions = findings.Where( f => f.CanConvert && f.Count( ValueMatch.Encrypted ) > 0 ).ToList();

            for ( var i = 0; i < questions.Count; i++ )
            {
                var column = questions[i].Column;
                var isLog = _logWords.Any( w => column.Table.IndexOf( w, StringComparison.Ordinal ) >= 0 );

                _output.WriteLine();
                _output.WriteLine( $"Unknown location {i + 1} of {questions.Count}: {column.Name}" );

                if ( column.AttributeId.HasValue )
                {
                    _output.WriteLine( $"  Attribute: {database.DescribeAttribute( column.AttributeId.Value )}" );
                }

                _output.WriteLine( $"  {questions[i].Count( ValueMatch.Encrypted ):N0} encrypted values. Sample row Ids: {string.Join( ", ", questions[i].SampleIds )}" );
                _output.WriteLine( "  convert  Something still reads this data, such as a plugin's saved password" );
                _output.WriteLine( "  ignore   Nothing reads it back, such as an old log. It can't be decrypted after the rotation" );
                _output.WriteLine( $"  Suggested: {( isLog ? "ignore, because the name looks like a log" : "convert" )}" );

                if ( !( Ask() is LocationAction action ) )
                {
                    return false;
                }

                runFile.Locations.Add( new RunLocation
                {
                    Name = column.Name,
                    Action = action,
                    ExpectedCount = database.CountRows( RowSource.ForUnknown( column, null, profile.Locations ) ),
                    Unknown = column
                } );
            }

            return true;
        }

        private LocationAction? Ask()
        {
            while ( true )
            {
                _output.Write( "Type convert or ignore: " );

                switch ( _input.ReadLine()?.Trim().ToLowerInvariant() )
                {
                    case null:
                        return null;
                    case "convert":
                        return LocationAction.Convert;
                    case "ignore":
                        return LocationAction.Ignore;
                }
            }
        }

        /// <summary>
        /// Everything found in one unknown location.
        /// </summary>
        private sealed class Finding
        {
            private readonly Dictionary<ValueMatch, long> _counts = new Dictionary<ValueMatch, long>();

            public Finding( UnknownColumn column, bool canConvert )
            {
                Column = column;
                CanConvert = canConvert;
            }

            public UnknownColumn Column { get; }

            public bool CanConvert { get; }

            public List<long> SampleIds { get; } = new List<long>();

            public long Count( ValueMatch match ) => _counts.TryGetValue( match, out var count ) ? count : 0;

            public void Add( ValueMatch match, long? rowId )
            {
                _counts[match] = Count( match ) + 1;

                if ( match == ValueMatch.Encrypted && rowId.HasValue && SampleIds.Count < SampleCount )
                {
                    SampleIds.Add( rowId.Value );
                }
            }
        }
    }
}
