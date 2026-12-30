using System.IO;

using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Removes the progress tables after everyone has signed off.
    /// </summary>
    internal sealed class CleanupCommand
    {
        private readonly TextReader _input;

        private readonly TextWriter _output;

        public CleanupCommand( TextReader input, TextWriter output )
        {
            _input = input;
            _output = output;
        }

        /// <returns>0 if there are no progress tables left, or 1 if they were kept.</returns>
        public int Run( string rockFolder )
        {
            var site = RockSite.Load( rockFolder );

            using ( var database = new RunDatabase( site.ConnectionString ) )
            {
                database.LockOutOtherCopies();

                var store = new ProgressStore( database );
                var run = store.FindRun();

                if ( run == null )
                {
                    _output.WriteLine( "There is nothing to clean up." );
                    return 0;
                }

                if ( !run.IsComplete )
                {
                    throw new ToolException( "The rotation isn't finished. Without the progress tables it can't be continued, so they were kept." );
                }

                if ( !site.HasOnlyKey( run.NewKeyFingerprint ) )
                {
                    throw new ToolException( "web.config on this server doesn't have the new key. Use update-config first, because it needs the progress tables." );
                }

                var waiting = database.CountOutOfDateRows();

                if ( waiting > 0 )
                {
                    _output.WriteLine( $"{waiting:N0} rows have display copies waiting to be rebuilt, which may still hold old values. Run Rock's Update Persisted Attribute Values job." );
                }

                _output.WriteLine( $"The list of {store.GetProblems( run ).Count:N0} rows with problems will be deleted too. It is also in the run's log." );

                if ( !Prompt.Confirm( _input, _output, "Has everyone signed off, and is web.config updated on every web server?" ) )
                {
                    _output.WriteLine( "Stopped. Nothing was deleted." );
                    return 1;
                }

                store.Delete();

                _output.WriteLine( "Deleted the progress tables. Now securely delete the key file, and each copy of the old web.config, once the old and new keys are stored safely." );

                return 0;
            }
        }
    }
}
