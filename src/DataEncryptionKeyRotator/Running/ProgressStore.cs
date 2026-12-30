using System;
using System.Collections.Generic;
using System.Data;
using System.Linq;

using DataEncryptionKeyRotator.Conversion;
using DataEncryptionKeyRotator.Site;

namespace DataEncryptionKeyRotator.Running
{
    /// <summary>
    /// The run's row in <c>_KeyRotationRun</c>.
    /// </summary>
    internal sealed class RunRecord
    {
        public Guid RunId { get; set; }

        public bool IsComplete { get; set; }

        public string RockVersion { get; set; }

        public string Profile { get; set; }

        public string RunFileHash { get; set; }

        public string OldKeyFingerprint { get; set; }

        public string NewKeyFingerprint { get; set; }

        public DateTime StartedUtc { get; set; }

        public DateTime? CompletedUtc { get; set; }
    }

    /// <summary>
    /// A location's row in <c>_KeyRotationProgress</c>.
    /// </summary>
    internal sealed class LocationProgress
    {
        public long LastId { get; set; }

        public long Converted { get; set; }

        public long PlainText { get; set; }

        public long Problems { get; set; }

        public bool IsComplete { get; set; }

        public long Rows => Converted + PlainText + Problems;
    }

    /// <summary>
    /// Saves converted data and the run's progress together in the Rock database, so the two can never disagree.
    /// </summary>
    internal sealed class ProgressStore
    {
        private const string ConvertingState = "Converting";

        private const string CompleteState = "Complete";

        private readonly RunDatabase _database;

        public ProgressStore( RunDatabase database )
        {
            _database = database;
        }

        /// <summary>
        /// Gets the run saved in this database, or <c>null</c> if there isn't one.
        /// </summary>
        public RunRecord FindRun()
        {
            if ( _database.Query( "SELECT OBJECT_ID( '[dbo].[_KeyRotationRun]' )", r => r.IsDBNull( 0 ) ).Single() )
            {
                return null;
            }

            return _database.Query(
                "SELECT [RunId], [State], [RockVersion], [Profile], [RunFileHash], [OldKeyFingerprint], [NewKeyFingerprint], [StartedUtc], [CompletedUtc] FROM [dbo].[_KeyRotationRun]",
                r => new RunRecord
                {
                    RunId = r.GetGuid( 0 ),
                    IsComplete = r.GetString( 1 ) == CompleteState,
                    RockVersion = r.GetString( 2 ),
                    Profile = r.GetString( 3 ),
                    RunFileHash = r.GetString( 4 ),
                    OldKeyFingerprint = r.GetString( 5 ),
                    NewKeyFingerprint = r.GetString( 6 ),
                    StartedUtc = r.GetDateTime( 7 ),
                    CompletedUtc = r.IsDBNull( 8 ) ? ( DateTime? ) null : r.GetDateTime( 8 )
                } ).SingleOrDefault();
        }

        /// <summary>
        /// Creates the progress tables and starts a run.
        /// </summary>
        public void Start( RunRecord run, IEnumerable<string> locations )
        {
            _database.InTransaction( () =>
            {
                _database.Execute( @"
CREATE TABLE [dbo].[_KeyRotationRun] (
    [RunId] UNIQUEIDENTIFIER NOT NULL PRIMARY KEY,
    [State] VARCHAR(20) NOT NULL,
    [RockVersion] VARCHAR(50) NOT NULL,
    [Profile] VARCHAR(50) NOT NULL,
    [RunFileHash] CHAR(64) NOT NULL,
    [OldKeyFingerprint] CHAR(64) NOT NULL,
    [NewKeyFingerprint] CHAR(64) NOT NULL,
    [StartedUtc] DATETIME2 NOT NULL,
    [CompletedUtc] DATETIME2 NULL
);

CREATE TABLE [dbo].[_KeyRotationProgress] (
    [RunId] UNIQUEIDENTIFIER NOT NULL,
    [Location] NVARCHAR(300) NOT NULL,
    [LastId] BIGINT NOT NULL,
    [ConvertedCount] BIGINT NOT NULL,
    [PlainTextCount] BIGINT NOT NULL,
    [ProblemCount] BIGINT NOT NULL,
    [IsComplete] BIT NOT NULL,
    CONSTRAINT [PK__KeyRotationProgress] PRIMARY KEY ( [RunId], [Location] )
);

CREATE TABLE [dbo].[_KeyRotationProblem] (
    [RunId] UNIQUEIDENTIFIER NOT NULL,
    [Location] NVARCHAR(300) NOT NULL,
    [RowId] BIGINT NOT NULL,
    [Reason] VARCHAR(20) NOT NULL,
    CONSTRAINT [PK__KeyRotationProblem] PRIMARY KEY ( [RunId], [Location], [RowId] )
);" );

                _database.Execute(
                    "INSERT INTO [dbo].[_KeyRotationRun] VALUES ( @RunId, @State, @RockVersion, @Profile, @RunFileHash, @OldKey, @NewKey, SYSUTCDATETIME(), NULL )",
                    ("@RunId", run.RunId),
                    ("@State", ConvertingState),
                    ("@RockVersion", run.RockVersion),
                    ("@Profile", run.Profile),
                    ("@RunFileHash", run.RunFileHash),
                    ("@OldKey", run.OldKeyFingerprint),
                    ("@NewKey", run.NewKeyFingerprint) );

                foreach ( var location in locations )
                {
                    _database.Execute( "INSERT INTO [dbo].[_KeyRotationProgress] VALUES ( @RunId, @Location, @LastId, 0, 0, 0, 0 )", ("@RunId", run.RunId), ("@Location", location), ("@LastId", long.MinValue) );
                }
            } );
        }

        public LocationProgress GetProgress( RunRecord run, string location ) => GetAllProgress( run ).Single( p => p.Location == location ).Progress;

        public IReadOnlyList<(string Location, LocationProgress Progress)> GetAllProgress( RunRecord run )
        {
            return _database.Query(
                "SELECT [Location], [LastId], [ConvertedCount], [PlainTextCount], [ProblemCount], [IsComplete] FROM [dbo].[_KeyRotationProgress] WHERE [RunId] = @RunId ORDER BY [Location]",
                r => (r.GetString( 0 ), new LocationProgress { LastId = r.GetInt64( 1 ), Converted = r.GetInt64( 2 ), PlainText = r.GetInt64( 3 ), Problems = r.GetInt64( 4 ), IsComplete = r.GetBoolean( 5 ) }),
                ("@RunId", run.RunId) );
        }

        public IReadOnlyList<(string Location, long RowId, string Reason)> GetProblems( RunRecord run )
        {
            return _database.Query( "SELECT [Location], [RowId], [Reason] FROM [dbo].[_KeyRotationProblem] WHERE [RunId] = @RunId ORDER BY [Location], [RowId]", r => (r.GetString( 0 ), r.GetInt64( 1 ), r.GetString( 2 )), ("@RunId", run.RunId) );
        }

        /// <summary>
        /// Saves one batch and moves the progress forward, or does neither.
        /// </summary>
        /// <param name="lastId">The location's last converted Id before this batch.</param>
        public void SaveBatch( RunRecord run, RowSource source, long lastId, IReadOnlyList<ConvertedRow> rows )
        {
            var converted = rows.Where( r => r.Result.Outcome == RowOutcome.Converted ).ToList();
            var problems = rows.Where( r => r.Result.Outcome == RowOutcome.Problem ).ToList();

            _database.InTransaction( () =>
            {
                if ( converted.Any() && UpdateRows( source, converted ) != converted.Count )
                {
                    throw new ToolException( $"Some rows in {source.Name} changed after they were read, so this batch wasn't saved. Something else is using the database. Stop it, then run this again." );
                }

                foreach ( var row in problems )
                {
                    _database.Execute( "INSERT INTO [dbo].[_KeyRotationProblem] VALUES ( @RunId, @Location, @RowId, @Reason )", ("@RunId", run.RunId), ("@Location", source.Name), ("@RowId", row.Id), ("@Reason", row.Result.Problem.ToString()) );
                }

                var updated = _database.Query( @"
UPDATE [dbo].[_KeyRotationProgress]
SET [LastId] = @BatchLastId,
    [ConvertedCount] = [ConvertedCount] + @Converted,
    [PlainTextCount] = [PlainTextCount] + @PlainText,
    [ProblemCount] = [ProblemCount] + @Problems
WHERE [RunId] = @RunId
    AND [Location] = @Location
    AND [LastId] = @LastId;
SELECT @@ROWCOUNT;",
                    r => r.GetInt32( 0 ),
                    ("@BatchLastId", rows[rows.Count - 1].Id),
                    ("@Converted", converted.Count),
                    ("@PlainText", rows.Count - converted.Count - problems.Count),
                    ("@Problems", problems.Count),
                    ("@RunId", run.RunId),
                    ("@Location", source.Name),
                    ("@LastId", lastId) ).Single();

                if ( updated != 1 )
                {
                    throw new ToolException( $"The progress for {source.Name} changed unexpectedly, so this batch wasn't saved." );
                }
            } );
        }

        public void CompleteLocation( RunRecord run, string location )
        {
            _database.Execute( "UPDATE [dbo].[_KeyRotationProgress] SET [IsComplete] = 1 WHERE [RunId] = @RunId AND [Location] = @Location", ("@RunId", run.RunId), ("@Location", location) );
        }

        public void CompleteRun( RunRecord run )
        {
            _database.Execute( "UPDATE [dbo].[_KeyRotationRun] SET [State] = @State, [CompletedUtc] = SYSUTCDATETIME() WHERE [RunId] = @RunId", ("@State", CompleteState), ("@RunId", run.RunId) );
        }

        /// <summary>
        /// Deletes the progress tables.
        /// </summary>
        public void Delete()
        {
            _database.InTransaction( () => _database.Execute( "DROP TABLE [dbo].[_KeyRotationProblem], [dbo].[_KeyRotationProgress], [dbo].[_KeyRotationRun]" ) );
        }

        private int UpdateRows( RowSource source, IReadOnlyList<ConvertedRow> rows )
        {
            using ( var batch = new DataTable() )
            {
                batch.Columns.Add( "RowId", typeof( long ) );
                batch.Columns.Add( "OldValue", typeof( string ) );
                batch.Columns.Add( "NewValue", typeof( string ) );

                foreach ( var row in rows )
                {
                    batch.Rows.Add( row.Id, row.OldText, row.Result.NewText );
                }

                _database.Execute( @"
IF OBJECT_ID( 'tempdb..#Batch' ) IS NULL
    CREATE TABLE #Batch ( [RowId] BIGINT NOT NULL PRIMARY KEY, [OldValue] NVARCHAR(MAX) NOT NULL, [NewValue] NVARCHAR(MAX) NOT NULL );
ELSE
    TRUNCATE TABLE #Batch;" );
                _database.BulkCopy( "#Batch", batch );
            }

            var column = RowSource.Quote( source.Column );
            var markCopies = source.OutOfDateColumn == null ? string.Empty : $", t.{RowSource.Quote( source.OutOfDateColumn )} = 1";

            // Comparing the old value stops the tool from overwriting a change made after the row was read.
            return _database.Query( $@"
UPDATE t
SET t.{column} = b.[NewValue]{markCopies}
FROM {source.QuotedTable} t
INNER JOIN #Batch b ON b.[RowId] = t.{RowSource.Quote( source.IdColumn )}
WHERE CAST( t.{column} AS NVARCHAR(MAX) ) COLLATE Latin1_General_BIN2 = b.[OldValue] COLLATE Latin1_General_BIN2;
SELECT @@ROWCOUNT;",
                r => r.GetInt32( 0 ) ).Single();
        }
    }
}
