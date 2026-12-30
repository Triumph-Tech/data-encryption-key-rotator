using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Crypto;
using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Scanning
{
    /// <summary>
    /// The queries only a scan needs. All of them only read.
    /// </summary>
    internal sealed class ScanDatabase : RockDatabase
    {
        private const string AttributeValueColumn = "AttributeValue.Value";

        public ScanDatabase( string connectionString ) : base( connectionString )
        {
        }

        /// <summary>
        /// Reads each value outside the known locations that contains the encryption prefix.
        /// </summary>
        public IEnumerable<PrefixMatch> FindPrefix( TextTable table, IReadOnlyList<Location> known )
        {
            var attributeId = table.Columns.Any( c => c.Name == AttributeValueColumn ) ? "t.[AttributeId]" : "NULL";
            var id = table.IdColumn == null ? "NULL" : $"CAST( t.{RowSource.Quote( table.IdColumn )} AS BIGINT )";
            var values = table.Columns.Select( c => $"CASE WHEN {RowSource.GetUnknownRows( c, known, $"%{NormalEncryption.Prefix}%" )} THEN t.{RowSource.Quote( c.Column )} END" );
            var where = table.Columns.Select( c => $"( {RowSource.GetUnknownRows( c, known, $"%{NormalEncryption.Prefix}%" )} )" );

            using ( var command = CreateCommand( $"SELECT {id}, {attributeId}, {string.Join( ", ", values )} FROM {RowSource.Quote( table.Schema )}.{RowSource.Quote( table.Name )} t WHERE {string.Join( " OR ", where )}" ) )
            using ( var reader = command.ExecuteReader() )
            {
                while ( reader.Read() )
                {
                    for ( var i = 0; i < table.Columns.Count; i++ )
                    {
                        if ( reader.IsDBNull( i + 2 ) )
                        {
                            continue;
                        }

                        var column = table.Columns[i];

                        yield return new PrefixMatch
                        {
                            RowId = reader.IsDBNull( 0 ) ? ( long? ) null : reader.GetInt64( 0 ),
                            Value = reader.GetString( i + 2 ),
                            Column = new UnknownColumn
                            {
                                Schema = column.Schema,
                                Table = column.Table,
                                Column = column.Column,
                                AttributeId = column.Name == AttributeValueColumn ? reader.GetInt32( 1 ) : ( int? ) null
                            }
                        };
                    }
                }
            }
        }

        /// <summary>
        /// Describes an attribute, so a person can tell what it is.
        /// </summary>
        public string DescribeAttribute( int attributeId )
        {
            return Query( @"
SELECT a.[Name], a.[Key], f.[Name], ISNULL( e.[Name], 'global' )
FROM [Attribute] a
INNER JOIN [FieldType] f ON f.[Id] = a.[FieldTypeId]
LEFT JOIN [EntityType] e ON e.[Id] = a.[EntityTypeId]
WHERE a.[Id] = @Id",
                r => $"\"{r.GetString( 0 )}\" (key {r.GetString( 1 )}, {r.GetString( 2 )} field on {r.GetString( 3 )})",
                ("@Id", attributeId) ).Single();
        }
    }

    internal sealed class PrefixMatch
    {
        public UnknownColumn Column { get; set; }

        public long? RowId { get; set; }

        public string Value { get; set; }
    }
}
