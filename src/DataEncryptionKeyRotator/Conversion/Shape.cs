using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

namespace DataEncryptionKeyRotator.Conversion
{
    /// <summary>
    /// A value found in a row's text, its exact position, and the kinds it could be.
    /// </summary>
    internal sealed class FoundValue
    {
        public FoundValue( string value, int start, int end, IReadOnlyList<ValueKind> kinds )
        {
            Value = value;
            Start = start;
            End = end;
            Kinds = kinds;
        }

        public string Value { get; }

        public int Start { get; }

        public int End { get; }

        public IReadOnlyList<ValueKind> Kinds { get; }
    }

    /// <summary>
    /// Where the values are in a row's text.
    /// </summary>
    internal abstract class Shape
    {
        /// <summary>
        /// Gets the values in order. Returns <c>false</c> if the text can't be read.
        /// </summary>
        public abstract bool TryFind( string text, out IReadOnlyList<FoundValue> values );

        /// <summary>
        /// The whole text is one value.
        /// </summary>
        public static Shape Whole( params ValueKind[] kinds ) => new ListShape( Array.Empty<char>(), kinds );

        /// <summary>
        /// A comma-separated list of values.
        /// </summary>
        public static Shape CommaList( params ValueKind[] kinds ) => new ListShape( new[] { ',' }, kinds );

        /// <summary>
        /// Values inside JSON.
        /// </summary>
        public static Shape Json( params JsonPath[] paths ) => new JsonShape( paths );

        /// <summary>
        /// The people mentioned in a note, such as <c>&lt;span class="mention" data-identifier="Wqx8yPkAez"&gt;@Ted Decker&lt;/span&gt;</c>.
        /// </summary>
        public static Shape Mentions( params ValueKind[] kinds ) => new MentionShape( kinds );

        private sealed class ListShape : Shape
        {
            private readonly char[] _separators;

            private readonly ValueKind[] _kinds;

            public ListShape( char[] separators, ValueKind[] kinds )
            {
                _separators = separators;
                _kinds = kinds;
            }

            public override bool TryFind( string text, out IReadOnlyList<FoundValue> values )
            {
                var found = new List<FoundValue>();
                var start = 0;

                // Splitting on no characters would split on spaces instead.
                foreach ( var entry in _separators.Length == 0 ? new[] { text } : text.Split( _separators ) )
                {
                    var value = _separators.Length == 0 ? entry : entry.Trim();
                    var valueStart = start + entry.IndexOf( value, StringComparison.Ordinal );

                    if ( value.Length > 0 )
                    {
                        found.Add( new FoundValue( value, valueStart, valueStart + value.Length, _kinds ) );
                    }

                    start += entry.Length + 1;
                }

                values = found;
                return true;
            }
        }

        private sealed class MentionShape : Shape
        {
            private const string Attribute = @"\s+(?<name>[^\s""'<>/=]+)(?:\s*=\s*(?:""(?<value>[^""]*)""|'(?<value>[^']*)'|(?<value>[^\s""'=<>`]+)))?";

            private static readonly Regex _span = new Regex( $@"<span(?:{Attribute})+\s*/?>", RegexOptions.Compiled | RegexOptions.IgnoreCase | RegexOptions.CultureInvariant );

            private static readonly Regex _attribute = new Regex( Attribute, RegexOptions.Compiled );

            private readonly ValueKind[] _kinds;

            public MentionShape( ValueKind[] kinds )
            {
                _kinds = kinds;
            }

            public override bool TryFind( string text, out IReadOnlyList<FoundValue> values )
            {
                values = _span.Matches( text ).Cast<Match>()
                    .Where( s => string.Equals( GetAttribute( s, "class" )?.Value, "mention", StringComparison.OrdinalIgnoreCase ) )
                    .Select( s => (Span: s, Value: GetAttribute( s, "data-identifier" )) )
                    .Where( m => m.Value?.Length > 0 )
                    .Select( m => new FoundValue( m.Value.Value, m.Span.Index + m.Value.Index, m.Span.Index + m.Value.Index + m.Value.Length, _kinds ) )
                    .ToList();

                return true;
            }

            /// <returns>The value and its position in the span, or <c>null</c>. Like a browser, only the first attribute with a name counts.</returns>
            private static Group GetAttribute( Match span, string name )
            {
                return _attribute.Matches( span.Value ).Cast<Match>()
                    .FirstOrDefault( a => string.Equals( a.Groups["name"].Value, name, StringComparison.OrdinalIgnoreCase ) )
                    ?.Groups["value"];
            }
        }

        private sealed class JsonShape : Shape
        {
            private readonly JsonPath[] _paths;

            public JsonShape( JsonPath[] paths )
            {
                _paths = paths;
            }

            public override bool TryFind( string text, out IReadOnlyList<FoundValue> values )
            {
                var found = new List<FoundValue>();

                values = found;

                if ( !JsonScanner.TryScan( text, out var scalars ) )
                {
                    return false;
                }

                foreach ( var scalar in scalars.Where( s => s.Value.Length > 0 ) )
                {
                    var path = _paths.FirstOrDefault( p => p.Matches( scalar.Path ) );

                    if ( path?.Inner == null )
                    {
                        if ( path != null )
                        {
                            found.Add( new FoundValue( scalar.Value, scalar.Start, scalar.End, path.Kinds ) );
                        }

                        continue;
                    }

                    // Most answers are ordinary text, not JSON.
                    if ( !path.Inner.CouldBeIn( scalar.Value ) )
                    {
                        continue;
                    }

                    if ( !Json( path.Inner ).TryFind( scalar.Value, out var innerValues ) )
                    {
                        return false;
                    }

                    var positions = JsonScanner.GetPositions( text, scalar );

                    found.AddRange( innerValues.Select( v => new FoundValue( v.Value, positions[v.Start], positions[v.End], v.Kinds ) ) );
                }

                return true;
            }
        }
    }

    /// <summary>
    /// A path to values inside JSON, such as <c>Registrants[].SignatureData</c>.
    /// </summary>
    /// <remarks>
    /// <c>[]</c> is every array entry and <c>*</c> is every property. <c> > </c>
    /// means the value is text that is JSON itself, and what follows is a path inside that.
    /// </remarks>
    internal sealed class JsonPath
    {
        private const string InnerSeparator = " > ";

        private readonly string[] _names;

        public JsonPath( string path, params ValueKind[] kinds )
        {
            var separatorIndex = path.IndexOf( InnerSeparator, StringComparison.Ordinal );
            var outer = separatorIndex < 0 ? path : path.Substring( 0, separatorIndex );

            _names = outer.Replace( "[]", ".[]" ).TrimStart( '.' ).Split( '.' );
            Inner = separatorIndex < 0 ? null : new JsonPath( path.Substring( separatorIndex + InnerSeparator.Length ), kinds );
            Kinds = kinds;
        }

        public JsonPath Inner { get; }

        public IReadOnlyList<ValueKind> Kinds { get; }

        /// <remarks>
        /// Ignores case, because Rock does when it reads these objects.
        /// </remarks>
        public bool Matches( string[] path )
        {
            return path.Length == _names.Length
                && path.Zip( _names, ( actual, name ) => name == "*" || string.Equals( actual, name, StringComparison.OrdinalIgnoreCase ) ).All( m => m );
        }

        /// <summary>
        /// Whether text mentions the property this path leads to.
        /// </summary>
        public bool CouldBeIn( string text ) => text.IndexOf( _names.Last( n => n != "[]" ), StringComparison.OrdinalIgnoreCase ) >= 0;
    }
}
