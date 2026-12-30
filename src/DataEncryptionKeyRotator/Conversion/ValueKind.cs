using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;

using DataEncryptionKeyRotator.Crypto;

namespace DataEncryptionKeyRotator.Conversion
{
    /// <summary>
    /// Why a row was left unchanged.
    /// </summary>
    internal enum ProblemReason
    {
        /// <summary>No key decrypts the value.</summary>
        Undecryptable,

        /// <summary>More than one key appears to decrypt the value, with different results.</summary>
        Ambiguous,

        /// <summary>The IdKey doesn't decode, or refers to a row that doesn't exist.</summary>
        BadIdKey,

        /// <summary>The text isn't valid JSON.</summary>
        BadJson,

        /// <summary>The converted text doesn't fit the column.</summary>
        TooLong
    }

    /// <summary>
    /// A converted value, or the reason it couldn't be converted.
    /// </summary>
    internal sealed class ValueResult
    {
        private ValueResult( string value, bool isDoubleEncrypted, ProblemReason? problem )
        {
            Value = value;
            IsDoubleEncrypted = isDoubleEncrypted;
            Problem = problem;
        }

        /// <summary>
        /// The new value, or <c>null</c> if there was a problem or the value is left alone.
        /// </summary>
        public string Value { get; }

        public bool IsDoubleEncrypted { get; }

        public ProblemReason? Problem { get; }

        /// <summary>
        /// The value stays as it is, and that isn't a problem.
        /// </summary>
        public static ValueResult LeftAlone { get; } = new ValueResult( null, false, null );

        public static ValueResult Converted( string value, bool isDoubleEncrypted = false ) => new ValueResult( value, isDoubleEncrypted, null );

        public static implicit operator ValueResult( ProblemReason problem ) => new ValueResult( null, false, problem );
    }

    /// <summary>
    /// What the kinds need to convert a value.
    /// </summary>
    internal sealed class ConversionContext
    {
        /// <param name="oldKeys">The site's current key, then its old keys.</param>
        /// <param name="idExists">Whether a table has a row with an Id.</param>
        public ConversionContext( IReadOnlyList<RockKey> oldKeys, RockKey newKey, Func<string, int, bool> idExists )
        {
            OldKeys = oldKeys;
            NewKey = newKey;
            IdExists = idExists;
        }

        public IReadOnlyList<RockKey> OldKeys { get; }

        public RockKey NewKey { get; }

        public Func<string, int, bool> IdExists { get; }
    }

    /// <summary>
    /// How one value is converted, wherever it was found.
    /// </summary>
    internal abstract class ValueKind
    {
        /// <summary>
        /// Whether the value has this kind's format. When a place allows several kinds, this decides which one is used.
        /// </summary>
        public abstract bool Matches( string value );

        /// <remarks>
        /// The new value is always letters, digits and <c>+ / = .</c>, so it never needs escaping.
        /// </remarks>
        public abstract ValueResult Convert( string value, ConversionContext context );
    }

    internal static class Encrypted
    {
        public static ValueKind Normal { get; } = new NormalKind();

        public static ValueKind ForPurpose( string purpose ) => new PurposeKind( purpose );

        public static bool HasPrefix( string value ) => value.StartsWith( NormalEncryption.Prefix, StringComparison.Ordinal );

        private static void ThrowIfChanged( bool decrypted, byte[] expected, byte[] actual )
        {
            if ( !decrypted || !expected.SequenceEqual( actual ) )
            {
                throw new InvalidOperationException( "A converted value didn't decrypt to the original. This is a mistake in the tool." );
            }
        }

        private sealed class NormalKind : ValueKind
        {
            public override bool Matches( string value ) => HasPrefix( value ) && value.IndexOf( '.' ) < 0;

            public override ValueResult Convert( string value, ConversionContext context )
            {
                byte[] plain = null;
                var format = EncryptionFormat.V1;

                foreach ( var key in context.OldKeys )
                {
                    if ( !NormalEncryption.TryDecrypt( value, key, out var candidate, out format ) )
                    {
                        continue;
                    }

                    if ( plain != null && !plain.SequenceEqual( candidate ) )
                    {
                        return ProblemReason.Ambiguous;
                    }

                    plain = candidate;
                }

                if ( plain == null )
                {
                    return ProblemReason.Undecryptable;
                }

                // Rock has sometimes encrypted a value twice.
                var isDoubleEncrypted = false;
                var text = Encoding.UTF8.GetString( plain );

                if ( Matches( text ) )
                {
                    var inner = Convert( text, context );

                    if ( inner.Problem == ProblemReason.Ambiguous )
                    {
                        return ProblemReason.Ambiguous;
                    }

                    // If the inner text doesn't decrypt, it is ordinary text that only looks encrypted.
                    if ( inner.Problem == null )
                    {
                        plain = Encoding.UTF8.GetBytes( inner.Value );
                        isDoubleEncrypted = true;
                    }
                }

                var converted = NormalEncryption.Encrypt( plain, context.NewKey, format );

                ThrowIfChanged( NormalEncryption.TryDecrypt( converted, context.NewKey, out var check, out _ ), plain, check );

                return ValueResult.Converted( converted, isDoubleEncrypted );
            }
        }

        private sealed class PurposeKind : ValueKind
        {
            private readonly string _purpose;

            public PurposeKind( string purpose )
            {
                _purpose = purpose;
            }

            public override bool Matches( string value ) => HasPrefix( value ) && value.IndexOf( '.' ) >= 0;

            public override ValueResult Convert( string value, ConversionContext context )
            {
                foreach ( var key in context.OldKeys )
                {
                    if ( PurposeEncryption.TryDecrypt( value, key, _purpose, out var plain, out var format ) )
                    {
                        var converted = PurposeEncryption.Encrypt( plain, context.NewKey, _purpose, format );

                        ThrowIfChanged( PurposeEncryption.TryDecrypt( converted, context.NewKey, _purpose, out var check, out _ ), plain, check );

                        return ValueResult.Converted( converted );
                    }
                }

                return ProblemReason.Undecryptable;
            }
        }
    }

    /// <summary>
    /// An IdKey for a row in one table.
    /// </summary>
    internal sealed class IdKeyKind : ValueKind
    {
        private readonly string _table;

        private readonly bool _canBeDead;

        /// <param name="canBeDead">Whether Rock ignores an IdKey here that it can't find a row for, so leaving one alone changes nothing.</param>
        public IdKeyKind( string table, bool canBeDead = false )
        {
            _table = table;
            _canBeDead = canBeDead;
        }

        public override bool Matches( string value ) => true;

        public override ValueResult Convert( string value, ConversionContext context )
        {
            // Rock never uses the old keys for IdKeys.
            if ( !context.OldKeys[0].TryGetId( value, out var id ) || !context.IdExists( _table, id ) )
            {
                return _canBeDead ? ValueResult.LeftAlone : ProblemReason.BadIdKey;
            }

            var converted = context.NewKey.GetIdKey( id );

            if ( !context.NewKey.TryGetId( converted, out var check ) || check != id )
            {
                throw new InvalidOperationException( "A converted IdKey didn't decode to the original Id. This is a mistake in the tool." );
            }

            return ValueResult.Converted( converted );
        }
    }
}
