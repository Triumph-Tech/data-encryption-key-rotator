# Decisions

Each entry records what was decided and why. Dropping support for a Rock version always needs its own entry here.

## Decided

### 1. The source lives in its own repository

**Date:** 2026-12-23

The tool is kept separate from Rock's source.

### 2. The tool supports several Rock versions at once

**Date:** 2026-12-23

It starts with 17.x. Adding a version, such as v18, must not stop the tool from working on older ones. Dropping a version must be a deliberate choice, never a by-product of another decision or requirement. See "Supporting several Rock versions" in the [design](design.md).

### 3. Every unknown location needs an answer before converting

**Date:** 2026-12-23

Scan converts known locations automatically and searches the rest of the database for others. A person chooses convert or ignore for each unknown location, and scan doesn't write the run file until all have an answer. This way, plugin data can't be missed silently.

### 4. Rolling back means restoring the backup

**Date:** 2026-12-23

The tool has no undo mode. Run asks whether the database has been backed up before it starts. Rolling back is only for problems while the tool is running, or during the checks right after Rock starts and before outside users are allowed back in. After that, problems are fixed in place.

### 5. Past attribute values are converted

**Date:** 2026-12-23

Encrypted values in `AttributeValueHistorical` are converted, so that history stays readable.

### 6. Only known IdKey locations are converted

**Date:** 2026-12-23

The tool never searches for text or links that might contain an IdKey. IdKeys look like ordinary text, so guessing by length or position could report or change the wrong thing. Known locations come from reviewing Rock's source.

### 7. Values that can't be decrypted are left alone

**Date:** 2026-12-23

They stay unchanged and are reported. A person must accept the list before `web.config` is updated.

### 8. The tool has two main modes, scan and run

**Date:** 2026-12-23

Scan writes a run file and run carries it out. The run file lists locations, not rows, so it stays small on any database.

### 9. Progress is the last converted Id, kept in the database

**Date:** 2026-12-23

There is one progress record for each location, saved in the same transaction as the data. A record for every row would grow too large. A progress file could disagree with the data after a crash. A log file is still written, but only for people to read.

### 10. A quick scan is enough for the real database

**Date:** 2026-12-23

It recounts the known locations and checks only new tables and columns, which keeps downtime short. The accepted risk is missing encrypted data that first appeared in an already searched column after the full scan. Decision 26 removes that risk by keeping Rock offline between the two scans.

### 11. Every Rock version is reviewed for nested values, by exact release

**Date:** 2026-12-23

Rock saves some C# objects as JSON with encrypted values or IdKeys inside. Each supported version needs a source review to find them. These can arrive in dot releases, so each one records the exact release that introduced it, such as `19.4.0` instead of `19`. Decision 19 changed this to one release for each major version. See step 3 in [Validating a Rock release](validating-a-release.md).

### 12. IdKeys in saved filter names are not converted

**Date:** 2026-12-23

Some blocks use an IdKey in the name of a saved person preference. These are left alone. The only effect is that some saved filters go back to their defaults.

### 13. The release comes from Rock.Version.dll, and the database is assumed to match

**Date:** 2026-12-23

The file version of `bin\Rock.Version.dll` gives the exact release, and Rock uses the same file to report its own version. No version number was found in the database, so the tool assumes the database matches the installed files. See "Detecting the installed release" in the [design](design.md).

### 14. Run has a dry run option

**Date:** 2026-12-23

It uses the same code as a real run with the writes turned off, so problems with the data are found before anything is changed. It is recommended but not required, and it doesn't replace a rehearsal on a restored copy. See "Dry run" in the [design](design.md).

### 15. The operator confirms that Rock is not running

**Date:** 2026-12-23

Run asks the operator to confirm that IIS is stopped, instead of checking for `app_offline.htm`.

### 16. Each supported release is validated against the real Rock

**Date:** 2026-12-23

A helper program uses the release's own compiled files to create sample data and to confirm that Rock can read the tool's output. The samples are saved in this repository, so unit tests don't need Rock. See [Validating a Rock release](validating-a-release.md).

### 17. Encrypted values keep their format

**Date:** 2026-12-23

Rock 18.2.0 added a new encryption format. A value in the old format stays in that format with the new key, because the new one is longer and might not fit some columns. Upgrading old values could be a separate option later.

### 18. Every release with a different profile gets a full validation

**Date:** 2026-12-29. Replaces the decision from 2026-12-23 to validate only the releases that a site needs.

A release that stores something new, or stores it in a new format, is tested on a database with sample data. A release that stores the same things as a validated one gets only the quick check with Rock's own code. The source review covers every release in between, so data saved by a skipped release isn't missed. A release a site is waiting for can go first. See [Validating a Rock release](validating-a-release.md).

### 19. "Introduced in" is recorded for each major version

**Date:** 2026-12-23

Rock adds the same change to several major versions at different times, such as 17.12.0, 18.8.0 and 19.8.0. A single release number would be wrong for the others. An entry is converted whenever its table and column exist, and every known format is accepted on every release.

### 20. Rock rebuilds the display copies

**Date:** 2026-12-23

The tool leaves the `Persisted...Value` columns alone and marks each converted attribute row as out of date. Rock's Update Persisted Attribute Values job rebuilds them, and the tool reminds the operator to run it. This way the tool doesn't need to copy how Rock builds them for each field type and version. See "Display copies" in the [design](design.md).

### 21. IdKeys in attribute history are not converted

**Date:** 2026-12-23

If history is turned on for a setting that holds IdKeys, the past values keep the old IdKeys. They only show what the value was.

### 22. The first version supports only 17.14.1

**Date:** 2026-12-23

Other releases are added when a site needs them. The source review already covers 17.1.5 to 17.14.1, so the v17 inventory and profile keep the exact release for each change. That makes earlier 17.x releases quick to add.

### 23. Tests that need SQL Server use Testcontainers

**Date:** 2026-12-23

The tests start SQL Server in a Docker container instead of using LocalDB. Rock's own tests already work this way, so Rock developers have what they need.

Since 2026-12-29 the tests can also use a named server. GitHub's Windows machines can't run the Linux container, so releases are tested with LocalDB.

### 24. Rock 17.13.0 is supported

**Date:** 2026-12-23

A site may still be on 17.13. It uses the same encryption, IdKeys and saved locations as 17.14.1, so it needed only its own sample file and the check with Rock.

### 25. Rehearsals use a separate folder, not a database option

**Date:** 2026-12-23

`create-rehearsal` creates a stand-in for the website folder. An option to override only the database would let a rehearsal change the real `web.config`. The database name is optional, because a copy on Azure SQL often needs a whole new connection string.

### 26. Rock is offline for the whole process

**Date:** 2026-12-23

The runbook stops Rock before the backup, rehearsal and scans, instead of preparing on a live site days ahead. The data can't change between steps, so the rehearsal matches the real run. Rock is offline for longer in return.

### 27. Scan skips a few large Rock columns

**Date:** 2026-12-23

Sent emails and error details can be dozens of gigabytes and have nothing to convert. They also contain person tokens, which scan would list as needing work by hand. The list is short, reviewed for each release, shown during every scan and never includes plugin tables. The accepted risk is that scan can't report encrypted data that a plugin saved in one of those columns.

### 28. Rock 19.11.0 is supported before earlier 18.x and 19.x releases

**Date:** 2026-12-29

A site on 19.11.0 needs the tool. The source review covered every 18.x and 19.x release up to it, but only 19.11.0 was validated. The others follow, starting with the ones that have a different profile.

### 29. Saved filters are converted when a stale one would hide data

**Date:** 2026-12-29

Two blocks added in 18.x and 19.x save IdKeys as a filter for a list. With an old IdKey, the list would look empty. These are converted. Other saved filters only go back to their defaults, so decision 12 still applies to them.

### 30. Mentions are converted in notes, but not in connection activities

**Date:** 2026-12-29

Someone already mentioned in a note could otherwise be notified again. A mention is easy to find exactly, and only its IdKey changes. The supported releases refuse to save HTML in a connection activity, so its mentions are never read again.

AI chat history isn't converted. Its summaries are free text, so the tool would have to guess which words are IdKeys. See decision 6.

### 31. Releases come from version tags

**Date:** 2026-12-29

Pushing a tag such as `v1.2.0` publishes a release. The middle number goes up when a Rock version is added, and the last for fixes. Release notes come from `CHANGELOG.md`, and a test keeps its list of Rock versions the same as the tool's.
