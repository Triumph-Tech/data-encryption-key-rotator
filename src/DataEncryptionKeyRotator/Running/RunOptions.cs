using System.Linq;

namespace DataEncryptionKeyRotator.Running
{
    internal sealed class RunOptions
    {
        private const string DryRunFlag = "--dry-run";

        public string RockFolder { get; set; }

        public string RunFilePath { get; set; }

        public bool IsDryRun { get; set; }

        /// <summary>
        /// Where the new key is saved. Not used in a dry run.
        /// </summary>
        public string KeyFilePath { get; set; }

        public static RunOptions Parse( string[] args )
        {
            var isDryRun = args.Contains( DryRunFlag );
            var values = isDryRun
                ? new Arguments( args.Where( a => a != DryRunFlag ).ToArray(), "--rock", "--run-file" )
                : new Arguments( args, "--rock", "--run-file", "--key-file" );

            return new RunOptions
            {
                RockFolder = values.GetRequired( "--rock" ),
                RunFilePath = values.GetRequired( "--run-file" ),
                IsDryRun = isDryRun,
                KeyFilePath = isDryRun ? null : values.GetRequired( "--key-file" )
            };
        }
    }
}
