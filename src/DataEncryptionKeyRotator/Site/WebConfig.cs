using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Xml;
using System.Xml.Linq;

using DataEncryptionKeyRotator.Crypto;

namespace DataEncryptionKeyRotator.Site
{
    /// <summary>
    /// Changes the keys in <c>web.config</c>. Everything else in the file stays exactly the same.
    /// </summary>
    internal sealed class WebConfig
    {
        // Rock's lookup ignores case, and so must this.
        private static readonly Regex _keyNames = new Regex( "^(?:DataEncryptionKey|(?<old>OldDataEncryptionKey[0-9]*))$", RegexOptions.IgnoreCase | RegexOptions.Compiled );

        // A quoted value can contain >.
        private static readonly Regex _tag = new Regex( @"\G<(?:""[^""]*""|'[^']*'|[^""'>])*>", RegexOptions.Compiled );

        private static readonly Regex _value = new Regex( @"(?<=\svalue\s*=\s*)(?:""[^""]*""|'[^']*')", RegexOptions.Compiled );

        private readonly string _path;

        public WebConfig( string rockFolder )
        {
            _path = Path.Combine( rockFolder, "web.config" );
        }

        /// <summary>
        /// Confirms, without changing anything, that the file can be updated later.
        /// </summary>
        public void ConfirmCanUpdate()
        {
            CreateUpdated( RockKey.CreateKeyText() );

            try
            {
                // File.Replace also needs to create a file in the folder.
                File.WriteAllText( TemporaryPath, string.Empty );
                File.Delete( TemporaryPath );
                File.Open( _path, FileMode.Open, FileAccess.ReadWrite, FileShare.ReadWrite ).Dispose();
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                throw new ToolException( $"{_path} can't be changed: {ex.Message}" );
            }
        }

        /// <summary>
        /// Saves the new key and removes the old ones.
        /// </summary>
        /// <param name="backupPath">Where to save a copy of the original first.</param>
        public void Update( string newKeyText, string backupPath )
        {
            var updated = CreateUpdated( newKeyText );

            PrivateFile.Create( backupPath, File.ReadAllBytes( _path ) );

            if ( !TryReplace( updated ) )
            {
                Overwrite( updated, backupPath );
            }
        }

        /// <summary>
        /// Swaps in a new file, so the file is always completely old or completely new.
        /// </summary>
        /// <returns><c>false</c> if Windows wouldn't allow it, such as when another program has the file open.</returns>
        private bool TryReplace( byte[] updated )
        {
            try
            {
                using ( var stream = new FileStream( TemporaryPath, FileMode.Create, FileAccess.Write, FileShare.None, 4096, FileOptions.WriteThrough ) )
                {
                    stream.Write( updated, 0, updated.Length );
                    stream.Flush( flushToDisk: true );
                }

                // This also keeps the original file's permissions.
                for ( var attempt = 1; ; attempt++ )
                {
                    try
                    {
                        File.Replace( TemporaryPath, _path, null );
                        return true;
                    }
                    catch ( IOException ) when ( attempt < 5 )
                    {
                        // Something may have it open only for a moment, such as a virus scanner.
                        Thread.Sleep( 200 );
                    }
                }
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                return false;
            }
            finally
            {
                File.Delete( TemporaryPath );
            }
        }

        /// <summary>
        /// Writes into the existing file. This works in some cases where swapping it doesn't, but stopping partway would leave it incomplete.
        /// </summary>
        private void Overwrite( byte[] updated, string backupPath )
        {
            try
            {
                using ( var stream = new FileStream( _path, FileMode.Open, FileAccess.Write, FileShare.ReadWrite, 4096, FileOptions.WriteThrough ) )
                {
                    stream.Write( updated, 0, updated.Length );
                    stream.SetLength( updated.Length );
                    stream.Flush( flushToDisk: true );
                }

                if ( File.ReadAllBytes( _path ).SequenceEqual( updated ) )
                {
                    return;
                }
            }
            catch ( Exception ex ) when ( ex is IOException || ex is UnauthorizedAccessException )
            {
                throw new ToolException( $"{_path} can't be changed: {ex.Message} If the file is incomplete, put back the original from {backupPath}" );
            }

            throw new ToolException( $"{_path} wasn't saved correctly. Put back the original from {backupPath}" );
        }

        // IIS never serves files with this extension.
        private string TemporaryPath => Path.Combine( Path.GetDirectoryName( _path ), "web.keyrotation.config" );

        private byte[] CreateUpdated( string newKeyText )
        {
            var original = File.ReadAllBytes( _path );
            string text;
            Encoding encoding;

            using ( var reader = new StreamReader( new MemoryStream( original ), Encoding.UTF8, detectEncodingFromByteOrderMarks: true ) )
            {
                text = reader.ReadToEnd();
                encoding = reader.CurrentEncoding;
            }

            var mark = original.Take( encoding.GetPreamble().Length ).SequenceEqual( encoding.GetPreamble() ) ? encoding.GetPreamble() : new byte[0];
            byte[] Encode( string value ) => mark.Concat( encoding.GetBytes( value ) ).ToArray();

            // This is also false if the file has characters that couldn't be read.
            if ( !Encode( text ).SequenceEqual( original ) )
            {
                throw new ToolException( $"{_path} uses a text encoding this tool can't keep. Save it as UTF-8 first." );
            }

            var updated = ReplaceKeys( text, newKeyText );

            ThrowIfUnexpected( text, updated, newKeyText );

            return Encode( updated );
        }

        private static string ReplaceKeys( string text, string newKeyText )
        {
            var lineStarts = new List<int> { 0 };

            lineStarts.AddRange( Regex.Matches( text, "\r\n|\r|\n" ).Cast<Match>().Select( m => m.Index + m.Length ) );

            // Working backward keeps the earlier positions right.
            foreach ( var element in GetKeySettings( XDocument.Parse( text, LoadOptions.SetLineInfo | LoadOptions.PreserveWhitespace ) ).Reverse().ToList() )
            {
                var info = ( IXmlLineInfo ) element;

                // The position is that of the name, after the opening bracket.
                var start = lineStarts[info.LineNumber - 1] + info.LinePosition - 2;
                var tag = _tag.Match( text, start );

                if ( !IsOld( element ) )
                {
                    var value = _value.Match( tag.Value );

                    text = text.Substring( 0, start + value.Index + 1 ) + newKeyText + text.Substring( start + value.Index + value.Length - 1 );
                    continue;
                }

                var end = tag.Value.EndsWith( "/>" ) ? start + tag.Length : text.IndexOf( '>', text.IndexOf( "</", start + tag.Length, StringComparison.Ordinal ) ) + 1;
                var lineStart = lineStarts[info.LineNumber - 1];
                var lineEnd = Regex.Match( text.Substring( end ), @"\A[ \t]*(?:\r\n|\r|\n)" );

                // Remove the whole line if nothing else is on it.
                if ( lineEnd.Success && string.IsNullOrWhiteSpace( text.Substring( lineStart, start - lineStart ) ) )
                {
                    start = lineStart;
                    end += lineEnd.Length;
                }

                text = text.Remove( start, end - start );
            }

            return text;
        }

        /// <summary>
        /// Confirms that the new text has only the new key, and that nothing else is different.
        /// </summary>
        private static void ThrowIfUnexpected( string oldText, string newText, string newKeyText )
        {
            var oldConfig = XDocument.Parse( oldText );
            var newConfig = XDocument.Parse( newText );
            var newSettings = GetKeySettings( newConfig ).ToList();

            var isExpected = newSettings.Any() && newSettings.All( e => !IsOld( e ) && ( string ) e.Attribute( "value" ) == newKeyText );

            GetKeySettings( oldConfig ).Where( IsOld ).ToList().ForEach( e => e.Remove() );
            GetKeySettings( oldConfig ).ToList().ForEach( e => e.SetAttributeValue( "value", newKeyText ) );

            if ( !isExpected || !XNode.DeepEquals( oldConfig, newConfig ) )
            {
                throw new ToolException( "The keys in web.config can't be changed safely, because of how the file is written." );
            }
        }

        private static IEnumerable<XElement> GetKeySettings( XDocument config )
        {
            return config.Root.Elements( "appSettings" ).Elements( "add" ).Where( e => _keyNames.IsMatch( ( string ) e.Attribute( "key" ) ?? string.Empty ) );
        }

        private static bool IsOld( XElement setting ) => _keyNames.Match( ( string ) setting.Attribute( "key" ) ).Groups["old"].Success;
    }
}
