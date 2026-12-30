using System;
using System.Data.SqlClient;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text;
using System.Threading;

using DataEncryptionKeyRotator.Running;
using DataEncryptionKeyRotator.Scanning;

namespace DataEncryptionKeyRotator
{
    internal static class Program
    {
        private const string Usage = @"Rotates the DataEncryptionKey of a Rock site.

  scan --rock <folder> --run-file <file> [--from <file>]

    Finds encrypted data and writes a run file. Never changes any data.

    --rock      The website folder, which contains web.config
    --run-file  The run file to create
    --from      An earlier run file. Does a quick scan that reuses its answers

  run --dry-run --rock <folder> --run-file <file>

    Converts everything in the run file in memory and reports any problems.
    Never changes any data. Saves a log and its results beside the run file.

  run --rock <folder> --run-file <file> --key-file <file>

    Converts everything in the run file to a new key, then updates web.config.
    Rock must be stopped. Press Ctrl+C to stop safely, and run the same command
    again to continue.

    --key-file  Where to save the new key. It must be outside the website folder

  update-config --rock <folder> --key-file <file>

    Updates web.config on another web farm server, after run has finished.

  status --rock <folder>

    Shows the progress of each location. Never changes anything.

  cleanup --rock <folder>

    Deletes the tool's own progress tables, after everyone has signed off.

  create-rehearsal --rock <folder> --folder <new folder> [--database <name>]

    Creates a small stand-in for the website folder that uses a copy of the
    database. Use it as --rock to try every other command safely.

    --database  The copy's name, if it is on the same server with the same login.
                Leave it out to paste a whole connection string instead

  --version

    Shows the version of this tool.";

        private static int Main( string[] args )
        {
            AppDomain.CurrentDomain.AssemblyResolve += LoadEmbeddedLibrary;

            return Run( args );
        }

        // Separate from Main, so the libraries aren't needed until they can be loaded.
        private static int Run( string[] args )
        {
            try
            {
                switch ( args.FirstOrDefault() )
                {
                    case "scan":
                        return new ScanCommand( Console.In, Console.Out ).Run( ScanOptions.Parse( args ) );

                    case "run":
                        return Convert( RunOptions.Parse( args ) );

                    case "update-config":
                        var values = new Arguments( args, "--rock", "--key-file" );
                        return new UpdateConfigCommand( Console.In, Console.Out ).Run( values.GetRequired( "--rock" ), values.GetRequired( "--key-file" ) );

                    case "status":
                        new StatusCommand( Console.Out ).Run( new Arguments( args, "--rock" ).GetRequired( "--rock" ) );
                        return 0;

                    case "cleanup":
                        return new CleanupCommand( Console.In, Console.Out ).Run( new Arguments( args, "--rock" ).GetRequired( "--rock" ) );

                    case "create-rehearsal":
                        var rehearsal = new Arguments( args, "--rock", "--folder", "--database" );
                        return new CreateRehearsalCommand( Console.In, Console.Out, ReadSecret ).Run( rehearsal.GetRequired( "--rock" ), rehearsal.GetRequired( "--folder" ), rehearsal.Get( "--database" ) );

                    case "--version":
                        Console.WriteLine( typeof( Program ).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>().InformationalVersion );
                        return 0;

                    default:
                        Console.Error.WriteLine( Usage );
                        return 2;
                }
            }
            catch ( ToolException ex )
            {
                Console.Error.WriteLine( ex.Message );
                return 1;
            }
            catch ( SqlException ex )
            {
                Console.Error.WriteLine( $"SQL Server reported a problem: {ex.Message}" );
                return 1;
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                Console.Error.WriteLine( ex.Message );
                return 1;
            }
        }

        private static int Convert( RunOptions options )
        {
            if ( options.IsDryRun )
            {
                new DryRunCommand( Console.Out ).Run( options );
                return 0;
            }

            using ( var stop = new CancellationTokenSource() )
            {
                Console.CancelKeyPress += ( sender, e ) =>
                {
                    e.Cancel = true;
                    // The progress line may still be on screen.
                    Console.WriteLine( $"{Environment.NewLine}Stopping after this batch." );
                    stop.Cancel();
                };

                return new RunCommand( Console.In, Console.Out, stop.Token ).Run( options );
            }
        }

        /// <summary>
        /// Reads a line without showing it. This also avoids the console's limit of 254 characters, which a connection string can pass.
        /// </summary>
        private static string ReadSecret()
        {
            if ( Console.IsInputRedirected )
            {
                return Console.ReadLine();
            }

            var text = new StringBuilder();

            for ( var key = Console.ReadKey( intercept: true ); key.Key != ConsoleKey.Enter; key = Console.ReadKey( intercept: true ) )
            {
                if ( key.Key == ConsoleKey.Backspace )
                {
                    text.Length = Math.Max( 0, text.Length - 1 );
                }
                else if ( !char.IsControl( key.KeyChar ) )
                {
                    text.Append( key.KeyChar );
                }
            }

            Console.WriteLine();

            return text.ToString();
        }

        private static Assembly LoadEmbeddedLibrary( object sender, ResolveEventArgs args )
        {
            using ( var resource = Assembly.GetExecutingAssembly().GetManifestResourceStream( new AssemblyName( args.Name ).Name + ".dll" ) )
            {
                if ( resource == null )
                {
                    return null;
                }

                using ( var bytes = new MemoryStream() )
                {
                    resource.CopyTo( bytes );
                    return Assembly.Load( bytes.ToArray() );
                }
            }
        }
    }
}
