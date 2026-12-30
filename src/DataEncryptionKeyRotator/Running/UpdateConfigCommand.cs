using System.IO;

using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Updates <c>web.config</c> on another web farm server, after the run has finished.
    /// </summary>
    internal sealed class UpdateConfigCommand
    {
        private readonly TextReader _input;

        private readonly TextWriter _output;

        public UpdateConfigCommand( TextReader input, TextWriter output )
        {
            _input = input;
            _output = output;
        }

        /// <returns>0 if <c>web.config</c> has the new key, or 1 if it wasn't changed.</returns>
        public int Run( string rockFolder, string keyFilePath )
        {
            KeyFile.ConfirmLocation( keyFilePath, rockFolder );

            var site = RockSite.Load( rockFolder );
            var keyText = KeyFile.Load( keyFilePath ).DataEncryptionKey;
            var newFingerprint = new RockKey( keyText ).Fingerprint;
            RunRecord run;

            using ( var database = new RunDatabase( site.ConnectionString ) )
            {
                run = new ProgressStore( database ).FindRun();
            }

            if ( run == null )
            {
                throw new ToolException( "No rotation was found in this site's database, so web.config wasn't changed." );
            }

            if ( !run.IsComplete )
            {
                throw new ToolException( "The rotation isn't finished, so web.config wasn't changed. Finish it with run first." );
            }

            if ( newFingerprint != run.NewKeyFingerprint )
            {
                throw new ToolException( "This isn't the key file that the rotation used, so web.config wasn't changed." );
            }

            if ( site.HasOnlyKey( newFingerprint ) )
            {
                _output.WriteLine( "web.config already has the new key. Nothing was changed." );
                return 0;
            }

            var webConfig = new WebConfig( rockFolder );

            webConfig.ConfirmCanUpdate();

            // Data saved with a key that the run didn't have is among the rows it couldn't convert.
            if ( site.KeysFingerprint != run.OldKeyFingerprint )
            {
                _output.WriteLine( "WARNING: This server's old keys aren't the same as the ones the rotation started with. If this server saved data with a different key, that data wasn't converted." );

                if ( !Prompt.Confirm( _input, _output, "Do you want to replace them anyway?" ) )
                {
                    return StopUnchanged();
                }
            }

            if ( !Prompt.Confirm( _input, _output, "Is Rock stopped on this web server?" ) )
            {
                return StopUnchanged();
            }

            var backupPath = KeyFile.GetConfigBackupPath( keyFilePath );

            webConfig.Update( keyText, backupPath );

            _output.WriteLine( $"Updated web.config. The original is saved as {backupPath}" );
            _output.WriteLine( "If the key file was copied to this server, securely delete the copy." );

            return 0;
        }

        private int StopUnchanged()
        {
            _output.WriteLine( "Stopped. web.config wasn't changed." );
            return 1;
        }
    }
}
