using System;
using System.Collections.Generic;
using System.Linq;

using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// The queries only a run needs. Changes to Rock's data are in <see cref="ProgressStore"/>.
    /// </summary>
    internal sealed class RunDatabase : RockDatabase
    {
        // SQL Server can take a moment to release the lock of a copy that just closed.
        private const int LockTimeoutMilliseconds = 5000;

        public RunDatabase( string connectionString ) : base( connectionString )
        {
            Execute( "SET XACT_ABORT ON" );
        }

        /// <summary>
        /// Stops if another copy of the tool is running on this database. The lock lasts until the connection closes.
        /// </summary>
        public void LockOutOtherCopies()
        {
            if ( !TryLockOutOtherCopies( LockTimeoutMilliseconds ) )
            {
                throw new ToolException( "Another copy of this tool is already running on this database." );
            }
        }

        /// <param name="timeoutMilliseconds">How long to wait for another connection to release the lock.</param>
        /// <returns><c>false</c> if another connection has the lock on this database.</returns>
        public bool TryLockOutOtherCopies( int timeoutMilliseconds = 0 )
        {
            return Query( "DECLARE @Result INT; EXEC @Result = sp_getapplock @Resource = 'DataEncryptionKeyRotator', @LockMode = 'Exclusive', @LockOwner = 'Session', @LockTimeout = @Timeout; SELECT @Result;", r => r.GetInt32( 0 ), ("@Timeout", timeoutMilliseconds) ).Single() >= 0;
        }

        /// <summary>
        /// Azure SQL can have sessions of its own in the database, which can't be closed.
        /// </summary>
        public bool IsAzureSql => Query( "SELECT CAST( SERVERPROPERTY( 'EngineEdition' ) AS INT )", r => r.GetInt32( 0 ) ).Single() == 5;

        /// <summary>
        /// Gets who else is connected to the database, or <c>null</c> if the login isn't allowed to see them.
        /// </summary>
        public IReadOnlyList<string> GetOtherSessions()
        {
            // Azure SQL doesn't have server permissions.
            var canSeeSessions = IsAzureSql
                ? HasPermission( QuotedName, "DATABASE", "VIEW DATABASE STATE" )
                : HasPermission( null, null, "VIEW SERVER STATE" );

            if ( !canSeeSessions )
            {
                return null;
            }

            return Query( @"
SELECT CONCAT( ISNULL( [program_name], 'Unknown program' ), ' on ', ISNULL( [host_name], 'an unknown computer' ), ' (', COUNT( * ), ')' )
FROM sys.dm_exec_sessions
WHERE [is_user_process] = 1
    AND [database_id] = DB_ID()
    AND [session_id] <> @@SPID
GROUP BY [program_name], [host_name]",
                r => r.GetString( 0 ) );
        }

        /// <summary>
        /// Counts the attribute rows that Rock's job hasn't rebuilt the display copies of yet. Rock marks rows of its own too.
        /// </summary>
        public int CountOutOfDateRows()
        {
            return Query( "SELECT ( SELECT COUNT( * ) FROM [dbo].[AttributeValue] WHERE [IsPersistedValueDirty] = 1 ) + ( SELECT COUNT( * ) FROM [dbo].[Attribute] WHERE [IsDefaultPersistedValueDirty] = 1 )", r => r.GetInt32( 0 ) ).Single();
        }

        /// <summary>
        /// Gets which of these rows don't have their display copies marked out of date.
        /// </summary>
        public IReadOnlyList<long> GetUnmarkedIds( RowSource source, IReadOnlyList<long> ids )
        {
            return source.OutOfDateColumn == null || ids.Count == 0
                ? new List<long>()
                : Query( $"SELECT CAST( t.[Id] AS BIGINT ) FROM {source.QuotedTable} t WHERE t.{RowSource.Quote( source.OutOfDateColumn )} = 0 AND t.[Id] IN ( {string.Join( ", ", ids )} )", r => r.GetInt64( 0 ) );
        }

        /// <summary>
        /// Reads the next rows in Id order.
        /// </summary>
        /// <param name="lastId">The last Id already read, or <c>null</c> to start from the beginning.</param>
        public IReadOnlyList<(long Id, string Text)> ReadBatch( RowSource source, long? lastId, int batchSize )
        {
            var id = $"t.{RowSource.Quote( source.IdColumn )}";
            var after = lastId.HasValue ? $"{id} > @LastId AND " : string.Empty;

            // Without FAST, SQL Server can sort every matching row again for each batch.
            return Query(
                $"SELECT TOP ( @BatchSize ) CAST( {id} AS BIGINT ), t.{RowSource.Quote( source.Column )} FROM {source.QuotedTable} t WHERE {after}{source.Rows} ORDER BY {id} OPTION ( FAST 1 )",
                r => (r.GetInt64( 0 ), r.GetString( 1 )),
                ("@BatchSize", batchSize),
                ("@LastId", lastId ?? 0) );
        }

        /// <summary>
        /// Gets the most characters the column can hold, or <c>null</c> if there is no limit.
        /// </summary>
        public int? GetMaximumLength( RowSource source )
        {
            return Query( @"
SELECT CASE WHEN c.[max_length] = -1 OR TYPE_NAME( c.[system_type_id] ) IN ( 'text', 'ntext' ) THEN NULL
    WHEN TYPE_NAME( c.[system_type_id] ) IN ( 'nchar', 'nvarchar' ) THEN c.[max_length] / 2
    ELSE CAST( c.[max_length] AS INT ) END
FROM sys.columns c
WHERE c.[object_id] = OBJECT_ID( @Table )
    AND c.[name] = @Column",
                r => r.IsDBNull( 0 ) ? ( int? ) null : r.GetInt32( 0 ),
                ("@Table", source.QuotedTable),
                ("@Column", source.Column) ).Single();
        }

        public IEnumerable<int> GetIds( string table ) => Query( $"SELECT [Id] FROM [dbo].{RowSource.Quote( table )}", r => r.GetInt32( 0 ) );

        /// <summary>
        /// Gets what the login still needs permission to do in a real run.
        /// </summary>
        public IReadOnlyList<string> GetMissingPermissions( IEnumerable<RowSource> sources )
        {
            var missing = sources
                .Select( s => s.QuotedTable )
                .Distinct()
                .Where( t => !HasPermission( t, "OBJECT", "UPDATE" ) )
                .Select( t => $"Update {t}" )
                .ToList();

            if ( !HasPermission( QuotedName, "DATABASE", "CREATE TABLE" ) || !HasPermission( "[dbo]", "SCHEMA", "ALTER" ) )
            {
                missing.Add( "Create tables" );
            }

            return missing;
        }

        /// <summary>
        /// Gets the enabled triggers on the tables that will change. Rock doesn't have any of its own there.
        /// </summary>
        public IReadOnlyList<string> GetTriggers( IEnumerable<RowSource> sources )
        {
            return sources
                .Select( s => s.QuotedTable )
                .Distinct()
                .SelectMany( table => Query( "SELECT [name] FROM sys.triggers WHERE [parent_id] = OBJECT_ID( @Table ) AND [is_disabled] = 0", r => $"{table}: {r.GetString( 0 )}", ("@Table", table) ) )
                .ToList();
        }

        private string QuotedName => Query( "SELECT QUOTENAME( DB_NAME() )", r => r.GetString( 0 ) ).Single();

        private bool HasPermission( string name, string type, string permission )
        {
            return Query( "SELECT HAS_PERMS_BY_NAME( @Name, @Type, @Permission )", r => !r.IsDBNull( 0 ) && r.GetInt32( 0 ) == 1, ("@Name", ( object ) name ?? DBNull.Value), ("@Type", ( object ) type ?? DBNull.Value), ("@Permission", permission) ).Single();
        }
    }
}
