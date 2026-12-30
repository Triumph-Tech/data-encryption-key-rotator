using System;
using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// Reads and converts every row of a location, one batch at a time. It never writes anything.
    /// </summary>
    internal sealed class LocationConverter
    {
        public const int DefaultBatchSize = 500;

        private readonly RunDatabase _database;

        private readonly ConversionContext _context;

        private readonly int _batchSize;

        private readonly Dictionary<string, HashSet<int>> _ids = new Dictionary<string, HashSet<int>>();

        public LocationConverter( RunDatabase database, IReadOnlyList<RockKey> oldKeys, RockKey newKey, int batchSize = DefaultBatchSize )
        {
            _database = database;
            _context = new ConversionContext( oldKeys, newKey, IdExists );
            _batchSize = batchSize;
        }

        /// <param name="lastId">The last Id already converted, or <c>null</c> to start from the beginning.</param>
        public IEnumerable<IReadOnlyList<ConvertedRow>> Convert( RowSource source, long? lastId = null )
        {
            var maximumLength = _database.GetMaximumLength( source );

            while ( true )
            {
                var rows = _database.ReadBatch( source, lastId, _batchSize );

                if ( rows.Count == 0 )
                {
                    yield break;
                }

                yield return rows.Select( r => new ConvertedRow( r.Id, r.Text, RowConverter.Convert( r.Text, source.Shape, maximumLength, _context ) ) ).ToList();

                lastId = rows[rows.Count - 1].Id;
            }
        }

        private bool IdExists( string table, int id )
        {
            if ( !_ids.TryGetValue( table, out var ids ) )
            {
                ids = new HashSet<int>( _database.GetIds( table ) );
                _ids.Add( table, ids );
            }

            return ids.Contains( id );
        }
    }

    internal sealed class ConvertedRow
    {
        public ConvertedRow( long id, string oldText, RowResult result )
        {
            Id = id;
            OldText = oldText;
            Result = result;
        }

        public long Id { get; }

        public string OldText { get; }

        public RowResult Result { get; }
    }
}
