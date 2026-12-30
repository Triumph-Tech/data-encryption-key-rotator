using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Scanning;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Converts everything in a run file in memory and reports any problems. Nothing in the database or <c>web.config</c> changes.
    /// </summary>
    internal sealed class DryRunCommand
    {
        private readonly TextWriter _output;

        public DryRunCommand( TextWriter output )
        {
            _output = output;
        }

        public DryRunResult Run( RunOptions options )
        {
            var runFile = RunFile.Load( options.RunFilePath );
            var site = RockSite.Load( options.RockFolder );
            var profile = Profile.For( site.Version );
            var logPath = Path.ChangeExtension( options.RunFilePath, ".dry-run.log" );
            var resultPath = Path.ChangeExtension( options.RunFilePath, DryRunResult.FileExtension );

            using ( var database = new RunDatabase( site.ConnectionString ) )
            {
                database.ConfirmAllTablesAreVisible();
                database.ConfirmLocations( profile.Locations );

                var plan = RunPlan.Create( runFile, site, profile, database );
                var sources = plan.Select( p => p.Source ).ToList();
                var result = new DryRunResult { RockVersion = site.Version, Database = runFile.Database, StartedUtc = DateTime.UtcNow };

                // Results from an earlier dry run must not be mistaken for this one if it stops early.
                File.Delete( resultPath );

                using ( var log = new StreamWriter( logPath ) { AutoFlush = true } )
                {
                    void Write( string text )
                    {
                        _output.WriteLine( text );
                        log.WriteLine( text );
                    }

                    Write( $"Dry run started {result.StartedUtc:u}. Nothing will be changed." );
                    Write( $"Rock {result.RockVersion}, database {result.Database}, run file {Path.GetFileName( options.RunFilePath )}" );
                    result.MissingPermissions.AddRange( database.GetMissingPermissions( sources ) );
                    result.Triggers.AddRange( database.GetTriggers( sources ) );
                    WriteList( Write, "A real run would fail, because the login in web.config isn't allowed to do these:", result.MissingPermissions );
                    WriteList( Write, "These triggers would run during a real run. Check what they do first:", result.Triggers );
                    Write( string.Empty );

                    // The key is never saved, and nothing encrypted with it leaves memory.
                    var converter = new LocationConverter( database, site.Keys, new RockKey( RockKey.CreateKeyText() ) );

                    foreach ( var (source, expectedCount) in plan )
                    {
                        result.Locations.Add( Convert( converter, source, expectedCount, Write, log ) );
                    }

                    result.FinishedUtc = DateTime.UtcNow;
                    WriteSummary( Write, result );
                }

                result.Save( resultPath );
                _output.WriteLine( $"Saved {logPath}" );
                _output.WriteLine( $"Saved {resultPath}" );

                return result;
            }
        }

        private DryRunLocation Convert( LocationConverter converter, RowSource source, long expectedCount, Action<string> write, TextWriter log )
        {
            var timer = Stopwatch.StartNew();
            var location = new DryRunLocation { Name = source.Name };

            using ( var progress = new ProgressLine( _output ) )
            {
                foreach ( var row in converter.Convert( source ).SelectMany( batch => batch ) )
                {
                    switch ( row.Result.Outcome )
                    {
                        case RowOutcome.Converted:
                            location.Converted++;
                            break;
                        case RowOutcome.PlainText:
                            location.PlainText++;
                            break;
                        case RowOutcome.Problem:
                            location.Problems++;
                            log.WriteLine( $"  PROBLEM  {source.Name}, row {row.Id}: {row.Result.Problem}" );
                            break;
                    }

                    if ( row.Result.HasDoubleEncryption )
                    {
                        log.WriteLine( $"  NOTE     {source.Name}, row {row.Id}: encrypted more than once" );
                    }

                    progress.ShowRows( source.Name, location.Rows, expectedCount );
                }
            }

            location.Seconds = Math.Round( timer.Elapsed.TotalSeconds, 1 );
            write( $"{source.Name}: {location.Converted:N0} converted, {location.PlainText:N0} plain text, {location.Problems:N0} with problems, {location.Seconds:N1} seconds" );

            if ( location.Rows != expectedCount )
            {
                write( $"  WARNING: The run file expected {expectedCount:N0} rows, but there are {location.Rows:N0}. The data has changed since the scan." );
            }

            return location;
        }

        private static void WriteList( Action<string> write, string heading, IReadOnlyList<string> items )
        {
            if ( items.Any() )
            {
                write( string.Empty );
                write( $"WARNING: {heading}" );
                items.ToList().ForEach( i => write( $"  {i}" ) );
            }
        }

        private static void WriteSummary( Action<string> write, DryRunResult result )
        {
            write( string.Empty );
            write( $"Finished in {( result.FinishedUtc - result.StartedUtc ).TotalMinutes:N1} minutes: {result.Locations.Sum( l => l.Converted ):N0} rows can be converted, {result.Locations.Sum( l => l.PlainText ):N0} are plain text, and {result.ProblemCount:N0} have problems." );

            if ( result.ProblemCount > 0 )
            {
                write( "Rows with problems are left unchanged in a real run. The log lists each one:" );

                foreach ( var location in result.Locations.Where( l => l.Problems > 0 ) )
                {
                    write( $"  {location.Problems,10:N0}  {location.Name}" );
                }
            }
        }
    }
}
