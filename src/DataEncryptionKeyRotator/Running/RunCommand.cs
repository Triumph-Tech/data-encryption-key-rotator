using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Threading;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Scanning;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Converts everything in a run file to a new key, verifies it, then updates <c>web.config</c>. Running it again continues where it stopped.
    /// </summary>
    internal sealed class RunCommand
    {
        private const int MaximumListLength = 20;

        private const string KeepOffline = "KEEP ROCK OFFLINE, because some data may already use the new key. Run the same command again to continue.";

        private readonly TextReader _input;

        private readonly TextWriter _output;

        private readonly CancellationToken _stop;

        private readonly int _batchSize;

        private StreamWriter _log;

        /// <param name="stop">Finishes the current batch, then stops.</param>
        public RunCommand( TextReader input, TextWriter output, CancellationToken stop, int batchSize = LocationConverter.DefaultBatchSize )
        {
            _input = input;
            _output = output;
            _stop = stop;
            _batchSize = batchSize;
        }

        /// <returns>0 once the rotation is finished, or 1 if it stopped earlier.</returns>
        public int Run( RunOptions options )
        {
            var runFile = RunFile.Load( options.RunFilePath );
            var site = RockSite.Load( options.RockFolder );
            var profile = Profile.For( site.Version );
            var webConfig = new WebConfig( options.RockFolder );

            KeyFile.ConfirmLocation( options.KeyFilePath, options.RockFolder );

            using ( var database = new RunDatabase( site.ConnectionString ) )
            using ( _log = new StreamWriter( Path.ChangeExtension( options.RunFilePath, ".run.log" ), append: true ) { AutoFlush = true } )
            {
                database.LockOutOtherCopies();
                database.ConfirmAllTablesAreVisible();
                database.ConfirmLocations( profile.Locations );

                var plan = RunPlan.Create( runFile, site, profile, database );
                var store = new ProgressStore( database );
                var run = store.FindRun();
                var isNew = run == null;

                Write( $"Rock {site.Version}, database {runFile.Database}, run file {Path.GetFileName( options.RunFilePath )}" );

                if ( isNew )
                {
                    webConfig.ConfirmCanUpdate();
                    run = CreateRun( options, site, profile );

                    if ( !ConfirmStart( options, runFile, plan, database ) )
                    {
                        return StopUnchanged();
                    }
                }
                else
                {
                    ConfirmSameRun( run, CreateRun( options, site, profile ) );
                    Write( "Continuing the run that was already started." );
                    Write( "Keep the original database backup. A backup taken since then has data under both keys." );

                    if ( !ConfirmOffline( options.RockFolder, database ) )
                    {
                        Write( KeepOffline );
                        return 1;
                    }
                }

                var key = OpenKeyFile( options, site, runFile.Database, isNew ? null : run );

                if ( isNew )
                {
                    run.NewKeyFingerprint = key.Fingerprint;
                    store.Start( run, plan.Select( p => p.Source.Name ) );
                }

                try
                {
                    return Finish( options, site, plan, database, store, run, key, webConfig );
                }
                catch ( Exception ex )
                {
                    _log.WriteLine( $"{DateTime.UtcNow:u} STOPPED: {ex.Message}" );
                    _output.WriteLine();
                    _output.WriteLine( KeepOffline );
                    throw;
                }
            }
        }

        private int Finish( RunOptions options, RockSite site, IReadOnlyList<(RowSource Source, long ExpectedCount)> plan, RunDatabase database, ProgressStore store, RunRecord run, RockKey newKey, WebConfig webConfig )
        {
            // Set if an earlier run stopped just after updating web.config.
            var isWebConfigUpdated = site.Keys[0].Fingerprint == run.NewKeyFingerprint;

            if ( isWebConfigUpdated && plan.Any( p => !store.GetProgress( run, p.Source.Name ).IsComplete ) )
            {
                throw new ToolException( "web.config already has the new key, but some data hasn't been converted. Put the old web.config back first." );
            }

            var converter = new LocationConverter( database, site.Keys, newKey, _batchSize );

            Write( string.Empty );

            if ( !plan.All( p => Convert( converter, p.Source, p.ExpectedCount, store, run ) ) || !Verify( plan, database, store, run, newKey ) )
            {
                Write( string.Empty );
                Write( $"Stopped. {KeepOffline}" );
                return 1;
            }

            if ( !isWebConfigUpdated )
            {
                if ( !AcceptResults( plan, store, run ) )
                {
                    Write( $"web.config wasn't changed. {KeepOffline}" );
                    return 1;
                }

                if ( RockSite.Load( options.RockFolder ).KeysFingerprint != run.OldKeyFingerprint )
                {
                    throw new ToolException( "The keys in web.config changed while this was running. Put the old web.config back first." );
                }

                var backupPath = KeyFile.GetConfigBackupPath( options.KeyFilePath );

                webConfig.Update( ReadKeyText( options ), backupPath );
                Write( $"Updated web.config. The original is saved as {backupPath}" );
            }

            store.CompleteRun( run );

            Write( string.Empty );
            Write( "The new key is now in web.config. Keep a secure backup of web.config, because the encrypted data can't be read without this key." );
            Write( string.Empty );
            Write( "Finished. Next:" );
            Write( "  1. On a web farm, use update-config on every other server before starting Rock there." );
            Write( "  2. Start Rock on one server and do the checks in the runbook before allowing outside users in." );
            Write( "  3. Run Rock's Update Persisted Attribute Values job, so display copies stop holding old values." );

            return 0;
        }

        private bool ConfirmStart( RunOptions options, RunFile runFile, IReadOnlyList<(RowSource Source, long ExpectedCount)> plan, RunDatabase database )
        {
            var sources = plan.Select( p => p.Source ).ToList();
            var missing = database.GetMissingPermissions( sources );

            if ( missing.Any() )
            {
                throw new ToolException( $"The login in web.config isn't allowed to: {string.Join( ", ", missing )}." );
            }

            foreach ( var (source, expectedCount) in plan )
            {
                var count = database.CountRows( source );

                if ( count != expectedCount )
                {
                    throw new ToolException( $"{source.Name} has {count:N0} rows, but the run file expected {expectedCount:N0}. Do another quick scan with Rock offline." );
                }
            }

            WriteLastDryRun( options, runFile );

            var triggers = database.GetTriggers( sources );

            if ( triggers.Any() )
            {
                WriteList( "These triggers will run as data is converted:", triggers );

                if ( !Confirm( "Have you checked that they are safe to run?" ) )
                {
                    return false;
                }
            }

            return ConfirmOffline( options.RockFolder, database ) && Confirm( "Has the database been backed up since Rock was stopped?" );
        }

        private bool ConfirmOffline( string rockFolder, RunDatabase database )
        {
            Write( string.Empty );
            Write( $"This changes the database {database.Name} and {Path.Combine( rockFolder, "web.config" )}." );

            if ( !Confirm( "Is Rock stopped on every web server, along with any separate job service?" ) )
            {
                return false;
            }

            var sessions = database.GetOtherSessions();

            if ( sessions == null )
            {
                Write( "The login in web.config can't see whether anything else is using the database, so that wasn't checked." );
            }
            else if ( sessions.Any() && database.IsAzureSql )
            {
                WriteList( "These are connected to the database. Azure SQL can have some of its own, but Rock and SQL tools must be closed:", sessions );

                return Confirm( "Are all of them Azure's own?" );
            }
            else if ( sessions.Any() )
            {
                throw new ToolException( $"Something else is connected to the database. Close it, then try again: {string.Join( ", ", sessions )}." );
            }

            return true;
        }

        private void WriteLastDryRun( RunOptions options, RunFile runFile )
        {
            var dryRun = DryRunResult.FindLatest( Path.GetDirectoryName( Path.GetFullPath( options.RunFilePath ) ), runFile.Database, runFile.RockVersion );

            Write( dryRun == null
                ? "WARNING: No dry run of this database was found beside the run file. A dry run finds problems before any data changes."
                : $"The last dry run finished {dryRun.FinishedUtc:u} and found {dryRun.ProblemCount:N0} rows with problems." );
        }

        /// <summary>
        /// Opens or creates the key file.
        /// </summary>
        /// <param name="run">The run being continued, or <c>null</c> for a new one.</param>
        private RockKey OpenKeyFile( RunOptions options, RockSite site, string database, RunRecord run )
        {
            if ( run != null )
            {
                var key = new RockKey( ReadKeyText( options ) );

                return key.Fingerprint == run.NewKeyFingerprint ? key : throw new ToolException( "This isn't the key file that the run started with." );
            }

            // One can be left from a run that stopped before it changed anything.
            var exists = File.Exists( options.KeyFilePath );
            var keyFile = exists ? KeyFile.Load( options.KeyFilePath ) : KeyFile.Create( options.KeyFilePath, database );
            var newKey = new RockKey( keyFile.DataEncryptionKey );

            if ( keyFile.Database != database || site.Keys.Any( k => k.Fingerprint == newKey.Fingerprint ) )
            {
                throw new ToolException( $"{options.KeyFilePath} is from another rotation. Choose a new name." );
            }

            Write( $"{( exists ? "Using the new key already in" : "Saved the new key in" )} {options.KeyFilePath}. Don't delete or move this file until the rotation is finished." );

            return newKey;
        }

        private bool Convert( LocationConverter converter, RowSource source, long expectedCount, ProgressStore store, RunRecord run )
        {
            var progress = store.GetProgress( run, source.Name );

            if ( !progress.IsComplete )
            {
                var lastId = progress.LastId;
                var done = progress.Rows;

                using ( var progressLine = new ProgressLine( _output ) )
                {
                    foreach ( var rows in converter.Convert( source, lastId ) )
                    {
                        store.SaveBatch( run, source, lastId, rows );
                        lastId = rows[rows.Count - 1].Id;
                        done += rows.Count;
                        progressLine.ShowRows( source.Name, done, expectedCount );

                        _log.WriteLine( $"{DateTime.UtcNow:u} {source.Name}: rows {rows[0].Id} to {lastId}, {rows.Count( r => r.Result.Outcome == RowOutcome.Converted )} converted, {rows.Count( r => r.Result.Outcome == RowOutcome.PlainText )} plain text" );

                        foreach ( var row in rows.Where( r => r.Result.Outcome == RowOutcome.Problem ) )
                        {
                            _log.WriteLine( $"  PROBLEM  {source.Name}, row {row.Id}: {row.Result.Problem}" );
                        }

                        foreach ( var row in rows.Where( r => r.Result.HasDoubleEncryption ) )
                        {
                            _log.WriteLine( $"  NOTE     {source.Name}, row {row.Id}: encrypted more than once" );
                        }

                        if ( _stop.IsCancellationRequested )
                        {
                            return false;
                        }
                    }
                }

                store.CompleteLocation( run, source.Name );
                progress = store.GetProgress( run, source.Name );
            }

            Write( $"{source.Name}: {progress.Converted:N0} converted, {progress.PlainText:N0} plain text, {progress.Problems:N0} with problems" );

            return true;
        }

        private bool Verify( IReadOnlyList<(RowSource Source, long ExpectedCount)> plan, RunDatabase database, ProgressStore store, RunRecord run, RockKey newKey )
        {
            var verifier = new Verifier( database, newKey, _batchSize );
            var problems = store.GetProblems( run ).ToLookup( p => p.Location, p => p.RowId );
            var failures = new List<string>();

            Write( string.Empty );
            Write( "Reading everything again with only the new key." );

            using ( var progressLine = new ProgressLine( _output ) )
            {
                foreach ( var (source, expectedCount) in plan )
                {
                    failures.AddRange( verifier.Check( source, expectedCount, store.GetProgress( run, source.Name ), new HashSet<long>( problems[source.Name] ), progressLine ) );

                    if ( _stop.IsCancellationRequested )
                    {
                        return false;
                    }
                }
            }

            if ( failures.Any() )
            {
                WriteList( "These checks failed:", failures );
                throw new ToolException( "The converted data didn't pass verification, so web.config wasn't changed. If running this again doesn't help, restore the database backup." );
            }

            Write( "Everything converted can be read with the new key." );

            return true;
        }

        private bool AcceptResults( IReadOnlyList<(RowSource Source, long ExpectedCount)> plan, ProgressStore store, RunRecord run )
        {
            var progress = plan.Select( p => store.GetProgress( run, p.Source.Name ) ).ToList();
            var problems = store.GetProblems( run );

            Write( string.Empty );
            Write( $"{progress.Sum( p => p.Converted ):N0} rows converted, {progress.Sum( p => p.PlainText ):N0} plain text, {problems.Count:N0} with problems." );

            if ( problems.Any() )
            {
                WriteList( "Rows with problems were left unchanged. Anything in them that still works with the old key will stop working:", problems.Select( p => $"{p.Location}, row {p.RowId}: {p.Reason}" ).ToList() );
            }

            return Confirm( $"{( problems.Any() ? "Do you accept these problems, and want to" : "Do you want to" )} update web.config now?" );
        }

        private static RunRecord CreateRun( RunOptions options, RockSite site, Profile profile )
        {
            return new RunRecord
            {
                RunId = Guid.NewGuid(),
                RockVersion = site.Version,
                Profile = profile.Name,
                RunFileHash = Sha256.GetHex( File.ReadAllBytes( options.RunFilePath ) ),
                OldKeyFingerprint = site.KeysFingerprint,
                NewKeyFingerprint = site.Keys[0].Fingerprint
            };
        }

        /// <param name="current">What a new run would record. Its new key is whichever key is in <c>web.config</c>.</param>
        private static void ConfirmSameRun( RunRecord run, RunRecord current )
        {
            if ( run.IsComplete )
            {
                throw new ToolException( "This database's rotation is already finished. Use cleanup before starting another one." );
            }

            if ( run.RunFileHash != current.RunFileHash )
            {
                throw new ToolException( "This isn't the run file that the run started with, or it was edited." );
            }

            if ( run.RockVersion != current.RockVersion || run.Profile != current.Profile )
            {
                throw new ToolException( $"The run started on Rock {run.RockVersion}, but this site is {current.RockVersion}." );
            }

            if ( run.OldKeyFingerprint != current.OldKeyFingerprint && run.NewKeyFingerprint != current.NewKeyFingerprint )
            {
                throw new ToolException( "The keys in web.config aren't the ones that the run started with. Put the old web.config back first." );
            }
        }

        private static string ReadKeyText( RunOptions options ) => KeyFile.Load( options.KeyFilePath ).DataEncryptionKey;

        private bool Confirm( string question )
        {
            var isYes = Prompt.Confirm( _input, _output, question );

            _log.WriteLine( $"{DateTime.UtcNow:u} {question} {( isYes ? "Yes" : "No" )}" );

            return isYes;
        }

        private int StopUnchanged()
        {
            Write( "Stopped. No Rock data was changed." );
            return 1;
        }

        private void WriteList( string heading, IReadOnlyList<string> items )
        {
            Write( heading );

            foreach ( var item in items )
            {
                _log.WriteLine( $"  {item}" );
            }

            foreach ( var item in items.Take( MaximumListLength ) )
            {
                _output.WriteLine( $"  {item}" );
            }

            if ( items.Count > MaximumListLength )
            {
                _output.WriteLine( $"  and {items.Count - MaximumListLength:N0} more, listed in the log" );
            }
        }

        private void Write( string text )
        {
            _output.WriteLine( text );
            _log.WriteLine( text.Length == 0 ? text : $"{DateTime.UtcNow:u} {text}" );
        }
    }
}
