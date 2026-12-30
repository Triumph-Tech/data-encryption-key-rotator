using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace DataEncryptionKeyRotator.Conversion
{
    /// <summary>
    /// A string or number in JSON, and exactly where it is.
    /// </summary>
    internal sealed class JsonScalar
    {
        /// <summary>
        /// The property names that lead to the value, with <c>[]</c> for an array entry.
        /// </summary>
        public string[] Path { get; set; }

        /// <summary>
        /// The value without its escaping.
        /// </summary>
        public string Value { get; set; }

        /// <summary>
        /// Where the value starts, after any quote.
        /// </summary>
        public int Start { get; set; }

        /// <summary>
        /// Where the value ends, before any quote.
        /// </summary>
        public int End { get; set; }
    }

    /// <summary>
    /// Reads JSON while keeping track of positions, so one value can be replaced without rewriting the rest.
    /// </summary>
    internal sealed class JsonScanner
    {
        // Deeper than anything Rock saves, and shallow enough not to overflow the stack.
        private const int MaximumDepth = 200;

        private static readonly Regex _number = new Regex( @"\G-?(?:0|[1-9][0-9]*)(?:\.[0-9]+)?(?:[eE][+-]?[0-9]+)?", RegexOptions.Compiled );

        private readonly string _text;

        private readonly List<string> _path = new List<string>();

        private readonly List<JsonScalar> _scalars = new List<JsonScalar>();

        private int _position;

        private JsonScanner( string text )
        {
            _text = text;
        }

        /// <summary>
        /// Gets every string and number. Returns <c>false</c> if the text isn't valid JSON.
        /// </summary>
        public static bool TryScan( string text, out IReadOnlyList<JsonScalar> scalars )
        {
            var scanner = new JsonScanner( text );

            try
            {
                scanner.ReadValue();
                scanner.SkipSpace();
                scalars = scanner._scalars;

                return scanner._position == text.Length;
            }
            catch ( FormatException )
            {
                scalars = null;
                return false;
            }
        }

        /// <summary>
        /// Gets where each character of a string's value came from, plus where the string ends.
        /// </summary>
        public static int[] GetPositions( string text, JsonScalar scalar )
        {
            var positions = new List<int>( scalar.Value.Length + 1 );
            var scanner = new JsonScanner( text ) { _position = scalar.Start };

            while ( scanner._position < scalar.End )
            {
                positions.Add( scanner._position );
                scanner.ReadCharacter();
            }

            positions.Add( scalar.End );

            return positions.ToArray();
        }

        private void ReadValue()
        {
            SkipSpace();

            switch ( Peek() )
            {
                case '{':
                    ReadItems( '}', () =>
                    {
                        SkipSpace();
                        var name = ReadString().Value;
                        SkipSpace();
                        Expect( ':' );

                        return name;
                    } );
                    break;
                case '[':
                    ReadItems( ']', () => "[]" );
                    break;
                case '"':
                    Add( ReadString() );
                    break;
                case 't':
                    ExpectWord( "true" );
                    break;
                case 'f':
                    ExpectWord( "false" );
                    break;
                case 'n':
                    ExpectWord( "null" );
                    break;
                default:
                    Add( ReadNumber() );
                    break;
            }
        }

        private void ReadItems( char end, Func<string> readName )
        {
            if ( _path.Count == MaximumDepth )
            {
                throw new FormatException();
            }

            _position++;
            SkipSpace();

            if ( Peek() == end )
            {
                _position++;
                return;
            }

            while ( true )
            {
                _path.Add( readName() );
                ReadValue();
                _path.RemoveAt( _path.Count - 1 );
                SkipSpace();

                if ( Peek() == end )
                {
                    _position++;
                    return;
                }

                Expect( ',' );
            }
        }

        private void Add( JsonScalar scalar )
        {
            scalar.Path = _path.ToArray();
            _scalars.Add( scalar );
        }

        private JsonScalar ReadString()
        {
            Expect( '"' );

            var start = _position;
            var value = new StringBuilder();

            while ( Peek() != '"' )
            {
                value.Append( ReadCharacter() );
            }

            return new JsonScalar { Value = value.ToString(), Start = start, End = _position++ };
        }

        private JsonScalar ReadNumber()
        {
            var match = _number.Match( _text, _position );

            if ( !match.Success )
            {
                throw new FormatException();
            }

            _position += match.Length;

            return new JsonScalar { Value = match.Value, Start = match.Index, End = _position };
        }

        /// <summary>
        /// Reads one character of a string, which may be escaped.
        /// </summary>
        private char ReadCharacter()
        {
            var character = Peek();

            _position++;

            if ( character != '\\' )
            {
                return character;
            }

            character = Peek();
            _position++;

            switch ( character )
            {
                case '"':
                case '\\':
                case '/':
                    return character;
                case 'b':
                    return '\b';
                case 'f':
                    return '\f';
                case 'n':
                    return '\n';
                case 'r':
                    return '\r';
                case 't':
                    return '\t';
                case 'u' when _position + 4 <= _text.Length && ushort.TryParse( _text.Substring( _position, 4 ), NumberStyles.AllowHexSpecifier, CultureInfo.InvariantCulture, out var code ):
                    _position += 4;
                    return ( char ) code;
                default:
                    throw new FormatException();
            }
        }

        private void SkipSpace()
        {
            while ( _position < _text.Length && " \t\r\n".IndexOf( _text[_position] ) >= 0 )
            {
                _position++;
            }
        }

        private char Peek() => _position < _text.Length ? _text[_position] : throw new FormatException();

        private void Expect( char character )
        {
            if ( Peek() != character )
            {
                throw new FormatException();
            }

            _position++;
        }

        private void ExpectWord( string word )
        {
            if ( string.CompareOrdinal( _text, _position, word, 0, word.Length ) != 0 )
            {
                throw new FormatException();
            }

            _position += word.Length;
        }
    }
}
