using System;
using System.Diagnostics;
using System.IO;

namespace DataEncryptionKeyRotator
{
    /// <summary>
    /// Shows that slow work is still going. On screen it is one line that updates in place, and it is removed when the work is done.
    /// When the output goes to a file, it is an ordinary line now and then.
    /// </summary>
    internal sealed class ProgressLine : IDisposable
    {
        private readonly TextWriter _output;

        // The most characters that fit on one line, or null to write ordinary lines.
        private readonly int? _width;

        private readonly TimeSpan _interval;

        private readonly Stopwatch _sinceLast = Stopwatch.StartNew();

        private int _shownLength;

        public ProgressLine( TextWriter output )
            : this( output, output == Console.Out && !Console.IsOutputRedirected ? Console.WindowWidth - 1 : ( int? ) null )
        {
        }

        public ProgressLine( TextWriter output, int? width, TimeSpan? interval = null )
        {
            _output = output;
            _width = width;
            _interval = interval ?? ( width.HasValue ? TimeSpan.FromMilliseconds( 200 ) : TimeSpan.FromSeconds( 30 ) );
        }

        /// <summary>
        /// Shows how much of one location is done, unless the last update was only a moment ago.
        /// </summary>
        public void ShowRows( string name, long rows, long total )
        {
            if ( _sinceLast.Elapsed >= _interval )
            {
                // The total comes from the scan, so it can be wrong if the data has changed.
                Write( rows <= total ? $"  {name}: {rows:N0} of {total:N0} ({100 * rows / Math.Max( total, 1 )}%)" : $"  {name}: {rows:N0}" );
            }
        }

        /// <summary>
        /// Shows a step that can take a long time by itself, so on screen it is never left out.
        /// </summary>
        public void ShowStep( string text )
        {
            if ( _width.HasValue || _sinceLast.Elapsed >= _interval )
            {
                Write( $"  {text}" );
            }
        }

        public void Dispose()
        {
            if ( _shownLength > 0 )
            {
                _output.Write( $"\r{new string( ' ', _shownLength )}\r" );
                _shownLength = 0;
            }
        }

        private void Write( string text )
        {
            _sinceLast.Restart();

            if ( !_width.HasValue )
            {
                _output.WriteLine( text );
                return;
            }

            text = text.Substring( 0, Math.Min( text.Length, Math.Max( _width.Value, 0 ) ) );

            // Spaces cover what is left of a longer line.
            _output.Write( $"\r{text.PadRight( _shownLength )}" );
            _shownLength = text.Length;
        }
    }
}
