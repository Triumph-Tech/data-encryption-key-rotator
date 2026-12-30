using System;
using System.Collections.Generic;
using System.Data;
using System.Data.SqlClient;
using System.Linq;

using DataEncryptionKeyRotator.Profiles;
using DataEncryptionKeyRotator.Scanning;

namespace DataEncryptionKeyRotator.Site
{
    /// <summary>
    /// The Rock database, with the queries every command needs.
    /// </summary>
    internal abstract class RockDatabase : IDisposable
    {
        // Rock's display copies. Its own job rebuilds the ones that matter.
        private static readonly string[] _displayCopies = { "AttributeValueHistorical.ValueFormatted" };

        private readonly SqlConnection _connection;

        private SqlTransaction _transaction;

        protected RockDatabase( string connectionString )
        {
            _connection = new SqlConnection( new SqlConnectionStringBuilder( connectionString ) { ApplicationName = "Data Encryption Key Rotator", Pooling = false }.ConnectionString );
            _connection.Open();
        }

        public string Name => Query( "SELECT ISNULL( CAST( SERVERPROPERTY( 'ServerName' ) AS NVARCHAR(256) ), 'Unknown server' ) + '/' + DB_NAME()", r => r.GetString( 0 ) ).Single();

        /// <summary>
        /// SQL Server hides tables from a login that can't use them, so a limited login would miss data without any warning.
        /// </summary>
        public void ConfirmAllTablesAreVisible()
        {
            if ( Query( "SELECT HAS_PERMS_BY_NAME( QUOTENAME( DB_NAME() ), 'DATABASE', 'SELECT' )", r => r.GetInt32( 0 ) ).Single() != 1 )
            {
                throw new ToolException( "The login in web.config can't read every table in this database, so a scan could miss encrypted data." );
            }
        }

        /// <summary>
        /// Confirms that the database has every known location, and that no row belongs to two of them.
        /// </summary>
        public void ConfirmLocations( IReadOnlyList<Location> locations )
        {
            var missing = locations
                .Select( l => (l.Table, l.Column) )
                .Concat( locations.Select( l => (l.Table, Column: RowSource.ForKnown( l ).OutOfDateColumn) ).Where( l => l.Column != null ) )
                .Where( l => Query( "SELECT COL_LENGTH( @Table, @Column )", r => r.IsDBNull( 0 ), ("@Table", $"[dbo].[{l.Table}]"), ("@Column", l.Column) ).Single() )
                .Select( l => $"{l.Table}.{l.Column}" )
                .Distinct()
                .ToList();

            if ( missing.Any() )
            {
                throw new ToolException( $"The database doesn't match the installed Rock release. Missing: {string.Join( ", ", missing )}." );
            }

            foreach ( var group in locations.GroupBy( l => (l.Table, l.Column) ).Where( g => g.Count() > 1 ) )
            {
                var matches = string.Join( " + ", group.Select( l => $"CASE WHEN {l.Rows} THEN 1 ELSE 0 END" ) );

                if ( Count( $"SELECT COUNT_BIG( * ) FROM [dbo].[{group.Key.Table}] t WHERE {matches} > 1" ) > 0 )
                {
                    throw new ToolException( $"Some rows in {group.Key.Table}.{group.Key.Column} belong to more than one known location. This is a mistake in the tool's profile." );
                }
            }
        }

        public long CountRows( RowSource source ) => Count( $"SELECT COUNT_BIG( * ) FROM {source.QuotedTable} t WHERE {source.Rows}" );

        /// <summary>
        /// Gets every column to search for unknown encrypted text.
        /// </summary>
        public IReadOnlyList<TextTable> GetTextTables( Profile profile )
        {
            var excluded = new HashSet<string>( profile.Locations.Where( l => l.Rows == null ).Select( l => $"{l.Table}.{l.Column}" ).Concat( profile.Skipped.SelectMany( s => s.Names ) ) );

            return Query( @"
SELECT s.[name], t.[name], c.[name], k.[IdColumn]
FROM sys.tables t
INNER JOIN sys.schemas s ON s.[schema_id] = t.[schema_id]
INNER JOIN sys.columns c ON c.[object_id] = t.[object_id]
OUTER APPLY (
    SELECT MAX( pc.[name] ) AS [IdColumn]
    FROM sys.indexes i
    INNER JOIN sys.index_columns ic ON ic.[object_id] = i.[object_id] AND ic.[index_id] = i.[index_id] AND ic.[key_ordinal] > 0
    INNER JOIN sys.columns pc ON pc.[object_id] = ic.[object_id] AND pc.[column_id] = ic.[column_id]
    WHERE i.[object_id] = t.[object_id]
        AND i.[is_primary_key] = 1
    HAVING COUNT( * ) = 1
        AND MAX( CASE WHEN TYPE_NAME( pc.[system_type_id] ) IN ( 'tinyint', 'smallint', 'int', 'bigint' ) THEN 1 ELSE 0 END ) = 1
) k
WHERE t.[is_ms_shipped] = 0
    AND c.[is_computed] = 0
    AND TYPE_NAME( c.[system_type_id] ) IN ( 'char', 'varchar', 'text', 'nchar', 'nvarchar', 'ntext' )
    AND t.[name] NOT LIKE '[_]KeyRotation%'
ORDER BY s.[name], t.[name], c.[column_id]",
                r => (Column: new TextColumn( r.GetString( 0 ), r.GetString( 1 ), r.GetString( 2 ) ), IdColumn: r.IsDBNull( 3 ) ? null : r.GetString( 3 )) )
                .Where( c => !excluded.Contains( c.Column.Name ) && !IsDisplayCopy( c.Column ) )
                .GroupBy( c => (c.Column.Schema, c.Column.Table) )
                .Select( g => new TextTable( g.Select( c => c.Column ), g.First().IdColumn ) )
                .ToList();
        }

        public void Execute( string sql, params (string Name, object Value)[] parameters )
        {
            using ( var command = CreateCommand( sql ) )
            {
                foreach ( var (name, value) in parameters )
                {
                    command.Parameters.AddWithValue( name, value );
                }

                command.ExecuteNonQuery();
            }
        }

        public void BulkCopy( string table, DataTable rows )
        {
            using ( var copy = new SqlBulkCopy( _connection, SqlBulkCopyOptions.Default, _transaction ) { DestinationTableName = table, BulkCopyTimeout = 0 } )
            {
                copy.WriteToServer( rows );
            }
        }

        /// <summary>
        /// Saves everything the action does, or nothing if it throws.
        /// </summary>
        public void InTransaction( Action action )
        {
            using ( _transaction = _connection.BeginTransaction() )
            {
                try
                {
                    action();
                    _transaction.Commit();
                }
                finally
                {
                    _transaction = null;
                }
            }
        }

        public void Dispose() => _connection.Dispose();

        private static bool IsDisplayCopy( TextColumn column )
        {
            return _displayCopies.Contains( column.Name )
                || ( column.Schema == "dbo" && column.Table == "AttributeValue" && column.Column.StartsWith( "Persisted", StringComparison.Ordinal ) )
                || ( column.Schema == "dbo" && column.Table == "Attribute" && column.Column.StartsWith( "DefaultPersisted", StringComparison.Ordinal ) );
        }

        protected long Count( string sql ) => Query( sql, r => r.GetInt64( 0 ) ).Single();

        public List<T> Query<T>( string sql, Func<SqlDataReader, T> read, params (string Name, object Value)[] parameters )
        {
            var rows = new List<T>();

            using ( var command = CreateCommand( sql ) )
            {
                foreach ( var (name, value) in parameters )
                {
                    command.Parameters.AddWithValue( name, value );
                }

                using ( var reader = command.ExecuteReader() )
                {
                    while ( reader.Read() )
                    {
                        rows.Add( read( reader ) );
                    }
                }
            }

            return rows;
        }

        // Searching a large table can take many minutes, so there is no time limit.
        protected SqlCommand CreateCommand( string sql ) => new SqlCommand( sql, _connection, _transaction ) { CommandTimeout = 0 };
    }
}
