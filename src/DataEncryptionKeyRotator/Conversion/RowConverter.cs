using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

namespace DataEncryptionKeyRotator.Conversion
{
    internal enum RowOutcome
    {
        Converted,

        /// <summary>Nothing in the row is encrypted.</summary>
        PlainText,

        /// <summary>At least one value failed, so nothing in the row changes.</summary>
        Problem
    }

    internal sealed class RowResult
    {
        public RowOutcome Outcome { get; set; }

        /// <summary>
        /// The text to save. Set only when the row was converted.
        /// </summary>
        public string NewText { get; set; }

        /// <summary>
        /// Set only when there was a problem.
        /// </summary>
        public ProblemReason? Problem { get; set; }

        public bool HasDoubleEncryption { get; set; }
    }

    /// <summary>
    /// Converts the text of one row in memory.
    /// </summary>
    internal static class RowConverter
    {
        /// <param name="maximumLength">The most characters the column can hold, or <c>null</c> if there is no limit.</param>
        public static RowResult Convert( string text, Shape shape, int? maximumLength, ConversionContext context )
        {
            if ( !shape.TryFind( text, out var values ) )
            {
                return Fail( ProblemReason.BadJson );
            }

            var changes = new List<(FoundValue Old, ValueResult New)>();

            foreach ( var value in values )
            {
                var kind = value.Kinds.FirstOrDefault( k => k.Matches( value.Value ) );

                if ( kind == null )
                {
                    if ( Encrypted.HasPrefix( value.Value ) )
                    {
                        return Fail( ProblemReason.Undecryptable );
                    }

                    continue;
                }

                var result = kind.Convert( value.Value, context );

                if ( result.Problem.HasValue )
                {
                    return Fail( result.Problem.Value );
                }

                if ( result.Value == null )
                {
                    continue;
                }

                changes.Add( (value, result) );
            }

            if ( changes.Count == 0 )
            {
                return new RowResult { Outcome = RowOutcome.PlainText };
            }

            var newText = Replace( text, changes );

            ThrowIfUnexpected( newText, shape, values, changes );

            if ( newText.Length > maximumLength )
            {
                return Fail( ProblemReason.TooLong );
            }

            return new RowResult { Outcome = RowOutcome.Converted, NewText = newText, HasDoubleEncryption = changes.Any( c => c.New.IsDoubleEncrypted ) };
        }

        private static RowResult Fail( ProblemReason problem ) => new RowResult { Outcome = RowOutcome.Problem, Problem = problem };

        private static string Replace( string text, List<(FoundValue Old, ValueResult New)> changes )
        {
            var newText = new StringBuilder( text.Length );
            var position = 0;

            foreach ( var (old, @new) in changes )
            {
                newText.Append( text, position, old.Start - position ).Append( @new.Value );
                position = old.End;
            }

            return newText.Append( text, position, text.Length - position ).ToString();
        }

        /// <summary>
        /// Reads the new text again to confirm that it has the same values in the same order, apart from the changes.
        /// </summary>
        private static void ThrowIfUnexpected( string newText, Shape shape, IReadOnlyList<FoundValue> oldValues, List<(FoundValue Old, ValueResult New)> changes )
        {
            var changed = changes.ToDictionary( c => c.Old, c => c.New.Value );
            var expected = oldValues.Select( v => changed.TryGetValue( v, out var value ) ? value : v.Value );

            if ( !shape.TryFind( newText, out var newValues ) || !newValues.Select( v => v.Value ).SequenceEqual( expected ) )
            {
                throw new InvalidOperationException( "The converted text doesn't contain the converted values. This is a mistake in the tool." );
            }
        }
    }
}
