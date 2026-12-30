# Design

How the tool works. For exactly what is converted on each Rock version, see [data-inventory](data-inventory/). For the steps to run it, see the [runbook](runbook.md).

## Goal and scope

Replace `DataEncryptionKey` in `web.config` and re-encrypt the stored data that depends on it, so the old key can be removed completely.

**In scope**

- Re-encrypt known encrypted data in the Rock database.
- Convert encrypted values and IdKeys nested inside known saved objects.
- Convert IdKeys only in known locations.
- Find and report other encrypted data, including plugin data.
- Update `web.config`, on more than one server if needed.
- Stop and resume safely at any point.

**Out of scope**

- `machineKey`, `PasswordKey`, the SignalR key and the database login.
- Hashes made with `PasswordKey`: `FinancialTransaction.CheckMicrHash` and `FinancialPersonBankAccount.AccountNumberSecured`.
- Files on disk, database backups, browser cookies, and links already sent or bookmarked.
- Replacing third-party credentials. If the database may have leaked, those must be replaced at each provider.

## Supporting several Rock versions

**Rule:** adding support for a new Rock version must never remove support for an older one. Dropping a version is a deliberate decision, recorded in the docs with the reason. It is never a side effect of another change.

### Design

- **One tool for all supported versions.** The same `.exe` runs on v17, v18 and later. There are no separate builds or branches per version.
- **A profile for each major Rock version.** A profile lists that version's encrypted columns, attributes, system settings, nested values, IdKey locations, key derivation, encryption formats and IdKey settings.
- **Exact releases inside each profile.** Every entry names the exact release that introduced it in each major version, such as `18.8.0` and `19.8.0`, not just `18`.
- **Shared engine.** Batching, progress, resuming, verification and `web.config` changes don't contain version checks. Differences belong in profiles.
- **Profiles build on each other.** The v18 profile starts from v17, and v19 starts from v18. Each lists only what was added, changed or removed. Released profiles are changed only to add a newly validated release or fix a mistake.
- **No reference to Rock's assemblies.** The tool has its own copy of the encryption and IdKey logic, so a Rock change can't alter how it handles older versions.

### How a location is described

Each known location in a profile has three separate parts:

| Part | Question it answers | Options |
|-|-|-|
| **Rows** | Which rows and column? | A table column, attributes by field type or Guid, a system setting, or a block setting |
| **Shape** | Where in the text are the values? | The whole value, a comma-separated list, or paths inside JSON |
| **Kind** | How is each value converted? | Normal encryption, purpose-specific encryption (with its purpose), or IdKey (with its table) |

Examples from v17:

| Location | Shape | Kind |
|-|-|-|
| `SignatureDocument.SignatureDataEncrypted` | Whole value | Normal |
| `core_ChatConfiguration` | JSON: `ApiSecret` | Normal |
| `RegistrationSession.RegistrationData` | JSON: `Registrants[].SignatureData` | Normal or purpose-specific, detected for each value |
| Saved check-in configurations | JSON: `TemplateId`, `AreaIds[]` | IdKey for `GroupType` |
| Mobile Check-in `Areas` | Comma-separated list | IdKey for `GroupType` |
| Mentions in notes | HTML: `data-identifier` of each mention | IdKey for `PersonAlias` |

A profile entry looks like this:

```csharp
new Location( "RegistrationSession.RegistrationData", "RegistrationSession", "RegistrationData", shape: Shape.Json(
    new JsonPath( "Registrants[].SignatureData", Encrypted.Normal, Encrypted.ForPurpose( "Rock.Blocks.Event.RegistrationEntry.SignedDocumentData" ) ),
    new JsonPath( "FieldValues.* > attributeMatrixKey", Encrypted.ForPurpose( "Rock.Field.Types.MatrixFieldType.AttributeMatrixKey" ) ) ) )
```

In a path, `[]` is every array entry, including when the whole text is an array, and `*` is every property. ` > ` means the value is text that is itself JSON, and the rest is a path inside it. Property names match in any case, as they do in Rock.

- **Shapes and kinds don't depend on each other.** A kind never knows whether its value came from JSON or a plain column.
- **One location can have several paths**, each with its own kinds. They are converted together, because they share a row.
- **Most new locations need only a new entry.** New code is needed only for a new shape or kind, which gets its own tests.
- Unknown locations marked convert use the whole value shape and the normal kind.

### Values that change in dot releases

Rock sometimes adds or changes saved values in a dot release. The data inventory records these for each one. The profile code doesn't yet, because every location in a profile is in all of that profile's supported releases. Add them to the code with the first release that needs them:

| Field | Example |
|-|-|
| Introduced in | `17.12.0`, `18.8.0`, `19.8.0` |
| Last written in | Blank if Rock still writes it |

**A higher version number doesn't mean newer code.** Rock adds the same change to several major versions at different times. The registration signature change above arrived in 17.12.0, 18.8.0 and 19.8.0, so an 18.3 site doesn't have it. That is why each major version has its own release number, and why the tool never compares releases across major versions.

- **If a table or column exists, it is converted**, whichever release is installed.
- **If it is missing,** the tool stops only if the installed release should have it. Otherwise it skips that entry.
- **Every known format is accepted on every release.** The tool identifies the format of each value and keeps it.
- **Entries are never removed because Rock stopped using them.** Upgrading Rock doesn't rewrite old data, so values from an earlier release can still be there.

### Encryption formats

Rock has two normal encryption formats:

| | v1 | v2 |
|-|-|-|
| Written by | 17.x, and 18.x up to 18.1.0 | 18.2.0 and later |
| Detects a wrong key or changed data | No | Yes, with an authentication code |
| Ends with | Encrypted data | The authentication code, then the bytes `V2` |
| Text encoding | UTF-8 | UTF-8 with a byte order mark, which Rock removes when reading |

- **A site on 18.2.0 or later can have both formats**, because upgrading Rock doesn't rewrite old values.
- **Each value keeps its format.** v2 values are longer, so changing v1 to v2 might not fit some columns.
- **Purpose-specific values** contain a v1 value before 18.2.0 and a v2 value from then on. The purpose code around it is the same.
- **IdKeys** are made the same way in every release checked, from 17.1.5 to the `develop` branch on 2026-12-23.

**A new v1 value must never end in the bytes `V2`.** Rock 18.2.0 and later would treat it as v2 and fail to read it. This happens by chance about once in 65,536 values. If it does, the tool encrypts the value again with a different IV. This applies on 17.x too, so the value survives a later upgrade.

**The length shows the format.** Without the 20 bytes at the start, a v1 value is a whole number of 16-byte blocks. A v2 value has 34 more bytes, so its length can never match v1. The tool uses this instead of the ending, so it also reads a v1 value that happens to end in `V2`, which Rock 18.2.0 and later can't.

The v2 key derivation is in the [v19 data inventory](data-inventory/v19.md).

### Validating a Rock release

Every release is validated before it is supported, including dot releases. See [Validating a Rock release](validating-a-release.md).

### Detecting the installed release

The tool reads the **file version** of `bin\Rock.Version.dll` in the Rock folder, such as `17.14.1`. Rock reports its own version from the same file.

- Read only the file's version details. Never load or run the DLL.
- Don't use the product version, such as `Rock McKinley 17.14`, because it leaves out the last number.
- If the file is missing or its version can't be read, stop.
- Alpha and final builds with the same number can't be told apart. For example, `17.12.0-alpha` reports `17.12.0`.

**The tool assumes the database matches this release.** It has no separate check of the database's version. The check that every needed table and column exists still applies, but it won't catch every mismatch.

### Choosing a profile

1. Detect the exact installed release and show it to the operator.
2. Use the matching profile. If there isn't one, or this release hasn't been validated, stop. Never fall back to the closest version.
3. Confirm that every table and column the installed release should have exists. If any are missing, stop.
4. Record the exact release and profile in `_KeyRotationRun`. A run can only be resumed with the same profile.

### Protecting older versions

- Each supported version keeps its own test data and expected results. All of them run on every change, and a failure in any version blocks a release.
- The docs include a table of supported versions, and a test confirms it matches the profiles in the tool.
- Updating .NET or a library must not drop a supported version. If it would, that needs its own decision first.

## Overview: scan, then run

The tool has two main modes. **Scan** finds the encrypted data and writes a run file. **Run** carries out that file.

| | Scan | Run |
|-|-|-|
| Rock | Should be offline, so the data can't change before the run | Must be offline |
| Changes data | No | Yes |
| Does | Finds known and unknown data, and asks about each unknown location | Converts, verifies, then updates `web.config` |
| Writes | The run file | Progress in the database, and a log file |

A **location** is one table and column, not one row. Some locations are narrower, such as the saved check-in configurations inside `AttributeValue.Value`. A location can contain several nested values, which are converted together. No row value may belong to more than one location, or it would be converted twice.

### How scan finds data

1. **Known locations** come from the profile for the installed Rock version. They are always converted, so nobody has to decide anything about them.
2. **Unknown locations** come from searching the other text columns for Rock's encrypted format, then testing whether the values decrypt with a configured key.
3. **Skipped columns** are listed in the profile. They are columns of Rock's own tables that can be very large and have nothing to convert, such as the text of sent emails. Scan shows each one and why. Plugin tables are always searched.

For each unknown location, scan shows the number of values and some sample row Ids, and asks for one answer:

- **Convert:** something still reads this data, such as a plugin's saved credential.
- **Ignore:** nothing reads it back, such as an old log.

Scan can suggest an answer, but a person always decides. **Scan doesn't write the run file until every unknown location has an answer.**

Unknown data in `AttributeValue.Value` is one location per attribute, because each attribute may need a different answer.

An unknown location can be converted only if its table has a single whole-number primary key, because progress depends on it. Scan reports any others, along with encrypted values inside longer text, as needing manual work.

### Full scan and quick scan

- **Full scan:** searches every text column that isn't skipped. It can be slow on a large database. Run it on a restored copy, as part of the rehearsal.
- **Quick scan:** recounts the locations in an earlier run file and searches only tables and columns that are new since then. It reuses the earlier answers, asks only about anything new, and writes a new run file. Run it on the real database after the rehearsal.

```powershell
DataEncryptionKeyRotator.exe scan --rock C:\inetpub\wwwroot --run-file D:\rotation\full.json
```

```powershell
DataEncryptionKeyRotator.exe scan --rock C:\inetpub\wwwroot --run-file D:\rotation\quick.json --from D:\rotation\full.json
```

Scan never replaces an existing run file. A quick scan must be on the same Rock release as the earlier run file. The login in `web.config` must be able to read every table, because SQL Server hides the others and scan would miss them.

A run file works only with the database it was made for. A quick scan can start from a run file made on a restored copy, and writes one for the current database.

A quick scan can miss encrypted data that first appeared in an already searched column after the full scan. That can't happen if Rock stays offline between the two scans, as the [runbook](runbook.md) requires. The tool still shows the full scan's age and warns if it is more than 7 days old.

### The run file

```json
{
  "rockVersion": "17.14.1",
  "profile": "v17",
  "database": "example-server/RockProduction",
  "fullScanUtc": "2027-01-04T15:00:00Z",
  "scanUtc": "2027-01-05T03:10:00Z",
  "locations": [
    { "name": "FinancialTransaction.CheckMicrEncrypted", "action": "convert", "expectedCount": 412000 },
    {
      "name": "_com_example_AuditLog.RequestData",
      "action": "ignore",
      "expectedCount": 41200,
      "unknown": { "schema": "dbo", "table": "_com_example_AuditLog", "column": "RequestData" }
    }
  ],
  "manualWork": [
    { "name": "_com_example_Note.Body", "count": 2, "reason": "Encrypted value inside longer text" }
  ],
  "searchedColumns": [ "Person.NickName", "_com_example_AuditLog.RequestData" ]
}
```

- `expectedCount` is every row with a value for a known location, including plain text. For an unknown location it is only the rows that start like an encrypted value.
- `unknown` says where an unknown location is. For attribute values it also has the `attributeId`.
- `manualWork` lists encrypted data the tool can't convert. A quick scan copies the earlier list without counting it again.
- `searchedColumns` tells a quick scan which columns are new.

It lists locations, not rows, so its size doesn't depend on how much data there is. It never contains keys, encrypted values or decrypted values.

## How data is changed

**Direct, parameterized SQL through ADO.NET.** The tool does not use Rock's models or Entity Framework, because saving through Rock could:

- write history and change modified dates
- start workflows and other save actions
- decrypt values with whichever key Rock has loaded

Encryption happens in the tool's memory. SQL Server never receives a key or a decrypted value. Only one batch is loaded at a time.

The tool will list any custom triggers on the affected tables and stop until someone accepts them.

### Progress tables

Progress is the last converted Id for each location. It is kept in the Rock database and saved in the same transaction as the data, so the two can never disagree. If a backup is restored, the progress is restored with it.

**Progress is never read from a file.** A file could fall behind the data in a crash, and the tool would then process rows that already use the new key.

```sql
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
);
```

- `_KeyRotationRun` has one row. `State` is `Converting` until `web.config` is updated, then `Complete`.
- `_KeyRotationProgress` has one row for each location. `LastId` starts at the lowest possible number.
- `_KeyRotationProblem` has one row for each value left unchanged because of a problem. It should be nearly empty. `Reason` is `Undecryptable`, `Ambiguous`, `BadIdKey`, `BadJson` or `TooLong`, which means the new text doesn't fit the column.
- Hashes and fingerprints are SHA-256. `OldKeyFingerprint` covers the current key and every old key. They stop a run from resuming with a different run file or key file.

### Reading a batch

Example for one location. Rows are read in Id order, starting after the last converted Id.

```sql
SELECT TOP ( @BatchSize ) t.[Id], t.[SignatureDataEncrypted]
FROM [dbo].[SignatureDocument] t
WHERE t.[Id] > @LastId
    AND t.[SignatureDataEncrypted] IS NOT NULL
    AND t.[SignatureDataEncrypted] <> ''
ORDER BY t.[Id]
OPTION ( FAST 1 );
```

Without `FAST 1`, SQL Server can sort every matching row again for each batch, which gets slower as the table grows.

Attribute rows use the same pattern, joined to `Attribute` and `FieldType` to match the Guids in the version's data inventory.

### Converting a row

Every location follows the same steps. A plain encrypted column is the simplest case: one value that covers the whole text.

1. **Find.** The shape returns each value and its exact position in the text. If the text can't be parsed, record `BadJson` and leave the row alone.
2. **Convert.** The kind converts each value, as described below. If any value fails, leave the whole row unchanged and record the reason.
3. **Put back.** Replace the old values at those positions. Never rebuild JSON from an object, because that could change formatting or drop properties the tool doesn't know about.
4. **Check.** The shape reads the new text again and confirms that only those values changed.

**JSON stored as text inside other JSON** is opened and handled with the same steps, then put back with the correct escaping. Matrix answers in registration sessions need this.

Counts are rows, not individual values.

### Converting a value

**Decrypted values stay as bytes** and are never turned into text, so conversion can't change them. For example, Rock drops a byte order mark from the start of the text when it reads a value, but the tool keeps it.

**Normal encryption**

1. If it doesn't have the encrypted format, leave it as plain text. A row with only plain text is counted as plain text.
2. Use its length to tell v1 from v2. See "Encryption formats".
3. For v2, check the authentication code with the current key and each old key. If none match, the reason is `Undecryptable`. A match is certain, so v2 can't be `Ambiguous`. For v1, decrypt with the current key and each old key, using the strict checks in the version's data inventory. If none pass, the reason is `Undecryptable`. If more than one passes with different results, it is `Ambiguous`.
4. If the decrypted text is itself an encrypted value, convert every layer and note the row in the log. If the inner text doesn't decrypt, it only looks encrypted, so keep it as it is.
5. Encrypt in the same format with the new key and a new random IV. If a v1 result ends in the bytes `V2`, repeat with another IV.
6. Decrypt the result in memory and confirm it matches the original text and length.

**Purpose-specific encryption**

1. Check the authentication code with the current key and each old key. If none match, the reason is `Undecryptable`.
2. Decrypt with the matching key, then encrypt and authenticate with the new key, the same purpose and the same inner format.
3. Decrypt the result in memory and confirm it matches the original text and length.

**IdKey**

1. Decode with the current key only, because IdKeys never use old keys.
2. Confirm that the Id exists in the table it refers to. If it doesn't decode or exist, the reason is `BadIdKey`. Mentions are the exception: Rock ignores one it can't find, so it is left alone and the rest of the note is still converted.
3. Encode the Id with the new key, then decode it to confirm it matches.

When a path allows several kinds, the format of the value decides which one is used.

### Display copies

Rock keeps display copies of attribute values in the `Persisted...Value` columns. **The tool never changes these columns.** Instead, it marks each row it converts as out of date, in the same update as the main value:

| Table | Column set to 1 |
|-|-|
| `AttributeValue` | `IsPersistedValueDirty` |
| `Attribute` | `IsDefaultPersistedValueDirty` |

- This applies to every converted row in these two tables, whatever its field type, including unknown locations marked convert.
- Rows that aren't converted keep their current setting.
- Rock's **Update Persisted Attribute Values** job then rebuilds the copies and clears the mark. By default it runs every night at 2:15 AM.
- Until the job runs, most of Rock ignores copies marked out of date and uses the main value. Anything that reads the columns directly, such as custom SQL, still sees the old copies.

### Writing a batch

Changed values are bulk-copied to a temporary table. The data and the progress are then written in one transaction.

```sql
SET XACT_ABORT ON;
BEGIN TRANSACTION;

UPDATE t
SET t.[SignatureDataEncrypted] = b.[NewValue]
FROM [dbo].[SignatureDocument] t
INNER JOIN #Batch b ON b.[RowId] = t.[Id]
WHERE CAST( t.[SignatureDataEncrypted] AS NVARCHAR(MAX) ) COLLATE Latin1_General_BIN2 = b.[OldValue] COLLATE Latin1_General_BIN2;

/* The tool rolls back and stops if the row count differs from the rows in #Batch. */

INSERT INTO [dbo].[_KeyRotationProblem] ( [RunId], [Location], [RowId], [Reason] )
SELECT @RunId, @Location, p.[RowId], p.[Reason]
FROM #Problem p;

UPDATE [dbo].[_KeyRotationProgress]
SET [LastId] = @BatchLastId,
    [ConvertedCount] = [ConvertedCount] + @Converted,
    [PlainTextCount] = [PlainTextCount] + @PlainText,
    [ProblemCount] = [ProblemCount] + @Problems
WHERE [RunId] = @RunId
    AND [Location] = @Location
    AND [LastId] = @LastId;

/* The tool also rolls back and stops unless exactly one progress row was updated. */

COMMIT TRANSACTION;
```

For `AttributeValue` and `Attribute`, the same `UPDATE` also sets the column described in "Display copies".

The old-value comparison stops the tool from overwriting a row that something else changed. `@BatchLastId` is the last Id read, including rows that weren't changed. The default batch size is 500.

## Commands

The tool is one `.exe` for .NET Framework 4.7.2, with its libraries embedded.

| Command | Changes data? | What it does |
|-|-|-|
| `scan` | No | Finds data, asks about unknown locations, and writes the run file. Has a full and a quick mode |
| `run` | Yes | Converts, verifies, asks for confirmation, then updates `web.config`. Run it again to resume |
| `run --dry-run` | No | Reads and converts everything in memory, and logs any problems. See "Dry run" |
| `update-config` | `web.config` only | Updates `web.config` on the other servers in a web farm, after `run` finishes |
| `status` | No | Shows progress for each location, whether this server's `web.config` has the new key, and how many display copies are waiting for the job |
| `cleanup` | Drops the progress tables | Used after everyone signs off. Repeats the reminder about the job if any attribute rows are still marked out of date |
| `create-rehearsal` | No | Creates a stand-in for the website folder that uses a copy of the database |

The connection string is read from `web.config`, following `configSource` to `web.ConnectionStrings.config`.

### What run does

```powershell
DataEncryptionKeyRotator.exe run --rock C:\inetpub\wwwroot --run-file D:\rotation\quick.json --key-file D:\rotation\key.json
```

1. Check the safety conditions below.
2. Generate the new key and save the key file. If a run stopped before changing any data, its key file is used again.
3. Create the progress tables.
4. Convert each location in the run file.
5. Verify the results by reading everything again with only the new key.
6. Show a summary, including any problem rows, and ask for confirmation.
7. Save a copy of the original `web.config` beside the key file, then update it.
8. Remind the operator to run Rock's **Update Persisted Attribute Values** job once Rock is back online.

Pressing Ctrl+C finishes the current batch and stops. Running the same command again resumes from the last converted Id, using the same key file. A resumed run always verifies everything again before offering to update `web.config`.

**Speed:** about 1 ms for each row on a developer PC, half of it verification. That is 8 to 9 minutes for 500,000 rows.

### The other commands

```powershell
DataEncryptionKeyRotator.exe update-config --rock C:\inetpub\wwwroot --key-file D:\rotation\key.json
DataEncryptionKeyRotator.exe status --rock C:\inetpub\wwwroot
DataEncryptionKeyRotator.exe cleanup --rock C:\inetpub\wwwroot
```

**`update-config`** changes `web.config` only if the run in the database is finished and used this key file. It asks the operator to confirm that Rock is stopped on that server, and saves a copy of the original beside the key file. If the server's old keys aren't the ones the run started with, it warns and asks again, because data saved with another key wasn't converted. If `web.config` already has the new key, it changes nothing.

**`status`** can be used at any time, including during a run.

**`create-rehearsal`** makes a folder with only the three files the tool reads: `web.config`, the connection strings file and `bin\Rock.Version.dll`. Every other command then works on the copy, including the `web.config` update.

```powershell
DataEncryptionKeyRotator.exe create-rehearsal --rock C:\inetpub\wwwroot --folder D:\rehearsal\site --database RockRehearsal
```

- **With `--database`**, it uses the real connection string with a different database name. **Without it**, it asks for a whole connection string and doesn't show it. It isn't an option on the command line, because that would leave the password in the command history.
- **It refuses the real database**, whatever server name is used. It takes the tool's application lock on the real database, then tries to take it on the copy. The lock blocks the second try only if both are the same database. If the real database can't be opened, it asks the operator to confirm.
- **It leaves out other connection strings**, and only Administrators and the current user can open the config files.
- **There is no option to override the database on other commands.** `run` also updates `web.config`, so overriding only the database would put the new key in the real `web.config` while the real data still used the old one.

**`cleanup`** stops if the run isn't finished, because it couldn't be continued without the progress tables. It also stops if this server's `web.config` doesn't have the new key, because `update-config` needs those tables. Another rotation can't start until `cleanup` is done. It never deletes the key file or the copies of the old `web.config`.

### Dry run

```powershell
DataEncryptionKeyRotator.exe run --dry-run --rock C:\inetpub\wwwroot --run-file D:\rotation\full.json
```

`run --dry-run` goes through every row in the run file without changing the database or `web.config`. It uses **the same code as a real run, with only the writes turned off**, so a crash caused by unexpected data shows up here first.

It does the following:

- Reads, converts and checks every row in memory, using a temporary random key that is never saved.
- Keeps going after a problem, so the log lists all of them.
- Confirms that each new value fits its column.
- Asks SQL Server whether the login can update the tables and create the progress tables.
- Lists custom triggers on the affected tables.
- Warns, but doesn't stop, if the counts no longer match the run file.

It doesn't change anything, so it doesn't need a backup or ask either question. The [runbook](runbook.md) runs it with Rock offline, so its results still apply to the real run. It saves no progress, so if it stops, start it again from the beginning.

**Results:** a log with the location, row Id and reason for each problem, plus totals and the time taken for each location. A small results file has the same totals. For `full.json`, they are saved beside it as `full.dry-run.log` and `full.dry-run.json`, and another dry run replaces them. Neither contains keys, encrypted values or decrypted values.

**A dry run is recommended, not required.** A real run shows when the last dry run for this database and Rock release finished and how many problems it found. It warns if there wasn't one.

**It doesn't replace a rehearsal on a restored copy.** Only a rehearsal tests the writes, including triggers, lock timeouts, transaction log space and total downtime. The dry run never writes and rolls back, because that would lock tables and fill the transaction log.

**Speed:** about 0.4 ms for each row on a developer PC with one old key, or 3 to 4 minutes for 500,000 rows. Memory stayed at 13 MB for 20,000 and 100,000 converted rows.

### Safety checks

A real run stops if any of these fail:

- The operator confirms that Rock is not running (see "Prompts before starting").
- No other sessions are using the database, if the login has permission to check. This includes SQL Server Management Studio. Azure SQL can have connections of its own, so there the tool lists them and asks the operator instead.
- The login can update every table and create the progress tables.
- `web.config` can be changed, and is written in a way the tool can edit safely.
- A person has accepted any custom triggers on the affected tables.
- On a new run, the operator confirms the database has been backed up (see "Prompts before starting").
- The Rock version has a supported profile (see "Supporting several Rock versions").
- The run file matches this database, Rock version and profile.
- On a new run, the counts in the run file still match the database. If not, do another quick scan.
- `DataEncryptionKey` is directly in `web.config`, not in an external or encrypted section.
- No other copy of the tool is running, enforced with a SQL application lock.

### Prompts before starting

Before changing anything, run shows the server, database and `web.config` that will change, then asks the operator to confirm:

1. **Rock is not running.** IIS is stopped on every web server, and so is any separate Rock job service. Asked every time, including when resuming.
2. **The database has been backed up** since Rock was stopped. Asked only on a new run.

The operator must type `yes` to each one. Any other answer stops the run. The tool doesn't check IIS or look for `app_offline.htm`.

A resumed run doesn't ask about the backup again. It reminds the operator to keep the original backup, because a backup taken partway through contains data under both keys.

### The key file

- It is written and flushed to disk before any data changes, in a folder **outside** the website. An existing file is never replaced.
- The copy of the original `web.config` is protected the same way, because it contains the old keys. Each attempt to update `web.config` saves its own copy.
- Run swaps in a new `web.config`, so the file is never half written. If Windows won't allow that after a few tries, it writes into the existing file and reads it back to check it. If that is interrupted, put the original back from the copy, then run again.
- Only Administrators and the current user can read it.
- Run tells the operator not to delete or move it until the rotation is finished. **Losing it partway means restoring the backup.** A second copy isn't required.
- Once `web.config` is updated, that is where the key is kept. Run then reminds the operator to keep a secure backup of `web.config`, because a database backup doesn't include the key.
- Keys never appear on screen, in logs or in command arguments.

### Progress on screen

Scan shows which table it is searching. Run and dry run show how many of a location's rows are done, both while converting and during the final check. It is one line that updates in place. If the output goes to a file, it is an ordinary line about every 30 seconds instead. There is no time estimate, because locations convert at different speeds.

### Logs

Run adds to a log file beside the run file, such as `quick.run.log` for `quick.json`. It is for people to read, with one line for each batch: the time, location, Id range and counts. For 500,000 rows, that is about 1,000 lines. Errors include the location and row Id.

Logs never contain keys, encrypted values or decrypted values. The tool never reads a log to decide where to resume.

## If it stops partway

| When it stops | State | What to do |
|-|-|-|
| During `scan` | No Rock data changed, and no run file written | Run `scan` again |
| In the middle of a batch | SQL Server rolls that batch back | Run `run` again |
| Between batches | The last converted Id is saved | Run `run` again |
| After converting, before `web.config` is updated | Data uses the new key, `web.config` has the old key | **Keep Rock offline.** Run `run` again |
| While updating `web.config` | It is either the old or the new file, never half of each | Run `run` again |

**Rock must stay offline from the first converted batch until every server has the new `web.config`.** Starting it early could misread data or save it with the wrong key.

## Rolling back

There is no undo mode. Rolling back means restoring the database backup and the old `web.config` together. It is only for the time before outside users are allowed back in, so no new data is lost. The steps are in the [runbook](runbook.md).

## Verification

Run must confirm all of these before it offers to update `web.config`:

1. Every location in the run file is complete.
2. Every encrypted value in a converted location decrypts with the new key alone and is valid UTF-8, except the listed problem rows.
3. For each location, the converted and problem counts add up to the expected count.
4. Every converted IdKey decodes to a row in the table it refers to.
5. Every row with nested values still parses, and each listed value in it was converted.
6. Every converted row in `AttributeValue` and `Attribute` is marked for its display copies to be rebuilt.
7. A person has accepted the list of problem rows.

## Testing

| Test | Passes when |
|-|-|
| Match with Rock | The tool reads every value in each release's sample file, and writes identical values given the same key, IV and text |
| Match for IdKeys | The tool matches the sample IdKeys in both directions |
| Both formats | v1 and v2 values in one table each convert and keep their format |
| v1 values ending in `V2` | The tool can read one, and never writes one |
| Self-test | A failed built-in sample stops the tool |
| Every target | Made-up data in each location in the version's data inventory converts correctly |
| Unusual values | Empty, plain text, damaged, non-English, very long and double-encrypted values are handled |
| Several old keys | Data from each old key converts |
| Interruption | The real program is killed partway through converting and verifying, and the resumed runs end with correct data |
| Wrong key file or run file | The tool refuses to continue |
| Dry run | It changes nothing, finds the same problems as a real run, and reports values that are too long and missing permissions |
| Prompts | Nothing changes unless the operator types `yes` to each one, and resuming asks again whether Rock is stopped |
| Restored backup | After a mid-run backup is restored, the run resumes correctly |
| Unknown data | Scan finds it, and won't write a run file until every location has an answer |
| Skipped columns | Scan shows them and doesn't search them, but still searches a plugin column with a similar name |
| Version detection | The exact release is read from `Rock.Version.dll`, and a missing or unreadable file stops the tool |
| Exact releases | Data from before and after each dot release change converts, and a missing table or column stops the tool only when the installed release should have it |
| Shapes and kinds | Each one is tested alone, and each combination used by a profile is tested together |
| Display copies | Every converted attribute row is marked, no other row is, and the copies themselves don't change. After Rock's job runs, no copy holds an old value |
| Nested values | Only the listed values change. Formatting, unknown properties and JSON inside JSON are preserved |
| Quick scan | Earlier answers are reused, and new tables and columns are found |
| Large tables | Memory stays flat with hundreds of thousands of rows |
| `web.config` | Only the intended settings differ |
| Every supported version | The full test set passes for every supported Rock version, not only the newest |
| Rehearsal | A restored production copy passes verification and the checks in the runbook |
