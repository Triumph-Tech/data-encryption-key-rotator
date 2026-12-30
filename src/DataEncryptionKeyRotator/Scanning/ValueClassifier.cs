using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.RegularExpressions;

using DataEncryptionKeyRotator.Crypto;

namespace DataEncryptionKeyRotator.Scanning
{
    internal enum ValueMatch
    {
        /// <summary>The whole value decrypts.</summary>
        Encrypted,

        /// <summary>Something inside longer text decrypts.</summary>
        InsideText,

        /// <summary>It has the purpose-specific format. That can't be confirmed without knowing the purpose.</summary>
        ForPurpose,

        /// <summary>It starts like an encrypted value, but no key decrypts it.</summary>
        NotDecrypted
    }

    internal static class ValueClassifier
    {
        // Text can hold an encrypted value escaped for a link or for JSON.
        private static readonly Regex _candidate = new Regex( NormalEncryption.Prefix + @"(?:[A-Za-z0-9+/=]|%2[BbFf]|%3[Dd]|\\u00(?:2[BbFf]|3[Dd])|\\/)+", RegexOptions.Compiled );

        private static readonly Regex _escape = new Regex( @"(?:%|\\u00)([0-9A-Fa-f]{2})", RegexOptions.Compiled );

        private static readonly Regex _purpose = new Regex( "^" + NormalEncryption.Prefix + @"[A-Za-z0-9+/]+=*\.[A-Za-z0-9+/]{43}=$", RegexOptions.Compiled );

        /// <param name="value">Text that contains the encryption prefix.</param>
        public static ValueMatch Classify( string value, IReadOnlyList<RockKey> keys )
        {
            if ( Decrypts( value, keys ) )
            {
                return ValueMatch.Encrypted;
            }

            if ( _purpose.IsMatch( value ) )
            {
                return ValueMatch.ForPurpose;
            }

            return _candidate.Matches( value ).Cast<Match>().Any( m => Decrypts( Unescape( m.Value ), keys ) )
                ? ValueMatch.InsideText
                : ValueMatch.NotDecrypted;
        }

        private static bool Decrypts( string value, IReadOnlyList<RockKey> keys ) => keys.Any( k => NormalEncryption.TryDecrypt( value, k, out _, out _ ) );

        private static string Unescape( string value ) => _escape.Replace( value, m => ( ( char ) Convert.ToInt32( m.Groups[1].Value, 16 ) ).ToString() ).Replace( "\\/", "/" );
    }
}
