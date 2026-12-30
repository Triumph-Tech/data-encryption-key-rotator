using System.IO;
using System.Linq;

using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Shows how far the rotation is. Never changes anything.
    /// </summary>
    internal sealed class StatusCommand
    {
        private readonly TextWriter _output;

        public StatusCommand( TextWriter output )
        {
            _output = output;
        }

        public void Run( string rockFolder )
        {
            var site = RockSite.Load( rockFolder );

            using ( var database = new RunDatabase( site.ConnectionString ) )
            {
                var store = new ProgressStore( database );
                var run = store.FindRun();

                if ( run == null )
                {
                    _output.WriteLine( "No rotation was found in this site's database. It hasn't started, or cleanup was already run." );
                    return;
                }

                _output.WriteLine( $"Rock {run.RockVersion}, started {run.StartedUtc:yyyy-MM-dd HH:mm:ss}Z{( run.IsComplete ? $", finished {run.CompletedUtc:yyyy-MM-dd HH:mm:ss}Z" : string.Empty )}" );
                _output.WriteLine();
                _output.WriteLine( "   Converted  Plain text    Problems" );

                foreach ( var (location, progress) in store.GetAllProgress( run ) )
                {
                    var state = progress.IsComplete ? string.Empty : progress.Rows == 0 ? " (not started)" : " (partly converted)";

                    _output.WriteLine( $"{progress.Converted,12:N0}{progress.PlainText,12:N0}{progress.Problems,12:N0}  {location}{state}" );
                }

                _output.WriteLine();
                _output.WriteLine( $"web.config on this server has {( site.HasOnlyKey( run.NewKeyFingerprint ) ? "the new key" : "NOT been updated" )}." );

                if ( !run.IsComplete )
                {
                    _output.WriteLine( "The rotation isn't finished. KEEP ROCK OFFLINE and use the run command to continue." );
                    return;
                }

                var waiting = database.CountOutOfDateRows();

                _output.WriteLine( waiting == 0
                    ? "No display copies are waiting to be rebuilt."
                    : $"{waiting:N0} rows have display copies waiting to be rebuilt. Run Rock's Update Persisted Attribute Values job." );
            }
        }
    }
}
