using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Reads every converted location again, using only the new key.
    /// </summary>
    internal sealed class Verifier
    {
        private readonly RunDatabase _database;

        private readonly LocationConverter _reader;

        public Verifier( RunDatabase database, RockKey newKey, int batchSize )
        {
            _database = database;

            // Converting from the new key to itself fails wherever the new key can't read a value.
            _reader = new LocationConverter( database, new[] { newKey }, newKey, batchSize );
        }

        /// <param name="problemIds">The rows already known to be left unchanged.</param>
        /// <returns>What is wrong, or an empty list.</returns>
        public IReadOnlyList<string> Check( RowSource source, long expectedCount, LocationProgress progress, HashSet<long> problemIds, ProgressLine progressLine )
        {
            var failures = new List<string>();
            long converted = 0;
            long plainText = 0;
            long problems = 0;

            foreach ( var batch in _reader.Convert( source ) )
            {
                var readable = new List<long>();

                foreach ( var row in batch )
                {
                    if ( problemIds.Contains( row.Id ) )
                    {
                        problems++;
                    }
                    else if ( row.Result.Outcome == RowOutcome.Problem )
                    {
                        failures.Add( $"{source.Name}, row {row.Id}: the new key can't read it ({row.Result.Problem})" );
                    }
                    else if ( row.Result.Outcome == RowOutcome.PlainText )
                    {
                        plainText++;
                    }
                    else
                    {
                        converted++;
                        readable.Add( row.Id );
                    }
                }

                failures.AddRange( _database.GetUnmarkedIds( source, readable ).Select( id => $"{source.Name}, row {id}: its display copies aren't marked out of date" ) );
                progressLine.ShowRows( $"Checking {source.Name}", converted + plainText + problems, expectedCount );
            }

            if ( !progress.IsComplete )
            {
                failures.Add( $"{source.Name}: not finished" );
            }

            if ( progress.Rows != expectedCount || (converted, plainText, problems) != (progress.Converted, progress.PlainText, progress.Problems) )
            {
                failures.Add( $"{source.Name}: the counts don't add up. Expected {expectedCount:N0} rows. Saved progress has {progress.Converted:N0} converted, {progress.PlainText:N0} plain text and {progress.Problems:N0} problems. The database has {converted:N0}, {plainText:N0} and {problems:N0}" );
            }

            return failures;
        }
    }
}
