# Data Encryption Key Rotator

A command-line tool that replaces a Rock RMS site's `DataEncryptionKey`, re-encrypts the stored data that depends on it, and updates `web.config`.

**Status:** In progress. The encryption and IdKey code matches every Rock version listed below, and all the commands work: `scan`, `run --dry-run`, `run`, `update-config`, `status`, `cleanup` and `create-rehearsal`. `run` has been tested on made-up databases and on Rock 17.14.1, 18.1.0, 18.2.4, 18.3.5, 18.10.1, 19.1.8 and 19.11.0 test sites, but not on a real site or on Azure SQL.

## Supported Rock versions

| Rock version | Status |
|-|-|
| 17.13.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 17.13.0 site |
| 17.14.1 | Also run on a full test site |
| 17.15.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 17.15.0 site |
| 18.1.0 | Also run on a full test site |
| 18.2.4 | Also run on a full test site |
| 18.3.5 | Also run on a full test site |
| 18.4.1 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.4.1 site |
| 18.5.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.5.0 site |
| 18.6.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.6.0 site |
| 18.7.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.7.0 site |
| 18.8.1 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.8.1 site |
| 18.9.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.9.0 site |
| 18.10.1 | Also run on a full test site |
| 18.11.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on an 18.11.0 site |
| 19.1.8 | Also run on a full test site |
| 19.2.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.2.0 site |
| 19.3.4 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.3.4 site |
| 19.4.4 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.4.4 site |
| 19.5.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.5.0 site |
| 19.6.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.6.0 site |
| 19.7.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.7.0 site |
| 19.8.1 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.8.1 site |
| 19.9.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.9.0 site |
| 19.10.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.10.0 site |
| 19.11.0 | Also run on a full test site |
| 19.12.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 19.12.0 site |

The data inventories for [v17](docs/data-inventory/v17.md), [v18](docs/data-inventory/v18.md) and [v19](docs/data-inventory/v19.md) list what is converted.

Each new release, including dot releases, must be validated before it is supported. See [Validating a Rock release](docs/validating-a-release.md). Adding a version never removes an older one. Dropping a version is a deliberate choice, recorded in [decisions](docs/decisions.md).

## Before you use it

- Rock must be offline while data is converted.
- You need a full database backup that has been tested.
- Some links, kiosks and integrations will need attention afterward. See "What will still break" in the [runbook](docs/runbook.md).

## Known gaps

The tool doesn't convert these. Rock keeps working, but expect these small changes afterward:

- **Old AI chats** may not find people, groups or other records they mentioned earlier. Start a new chat instead.
- **Some saved list filters** go back to their defaults, such as those in Group Placement and Connections Hub.
- **The File Asset Manager** forgets which folders were open.
- **Plugins** may save encrypted values or IdKeys in their own way. The tool finds most encrypted values and asks about them, but it can't find IdKeys.
- **IdKeys saved by hand**, such as in Lava, page content or workflow attributes, aren't found.

## Building

You need the .NET SDK, and Docker for the tests that use SQL Server. Testcontainers starts and removes the SQL Server container, and those tests are skipped if Docker isn't running. Run these from the root of the repository:

```powershell
dotnet build
```

```powershell
dotnet test
```

Two more tests compare the scan and conversion with a [v17](test-data/v17/README.md), [v18](test-data/v18/README.md) or [v19](test-data/v19/README.md) test database. They only read, and are skipped unless you name the website folder that uses one of them:

```powershell
$env:KEY_ROTATOR_TEST_ROCK = 'C:\path\to\RockWeb'; dotnet test
```

To use another SQL Server in place of Docker, set `KEY_ROTATOR_TEST_SQL` to its connection string. The login must be able to create databases and logins.

| Folder | Contents |
|-|-|
| `src` | The tool |
| `tools/RockSamples` | The helper that compares the tool with a real Rock release. It is never shipped |
| `tools/build-release.ps1` | Builds, tests and packages a release |
| `tests` | Automated tests. They don't need Rock |
| `test-data` | Samples made by Rock, and details of the test database |

## Releasing

Versions are `v1.Y.Z`. `Y` goes up when a Rock version is added, and `Z` goes up for fixes.

1. In [CHANGELOG.md](CHANGELOG.md), rename the `Next version` section to the new version, or add a section at the top if there isn't one. Include every supported Rock version, and links to that version's runbook and known gaps. A test fails if the list of versions is wrong.
2. Try it on your computer. This publishes nothing:

   ```powershell
   ./tools/build-release.ps1 -Version 1.0.0
   ```
3. Merge to `main`, then tag that commit with the version, such as `v1.0.0`, and push the tag.

GitHub then runs the tests, builds the tool, and attaches it as a ZIP to the release for that tag. It creates the release if there isn't one. The release notes always come from `CHANGELOG.md`, and replace any that were typed on GitHub.

`DataEncryptionKeyRotator.exe --version` shows which version you have. A build that isn't a release shows `0.0.0-dev`.

## Documentation

- [Design](docs/design.md): how it changes data, resumes and verifies its work
- Data inventories for [v17](docs/data-inventory/v17.md), [v18](docs/data-inventory/v18.md) and [v19](docs/data-inventory/v19.md): exactly what is converted
- [Runbook](docs/runbook.md): steps for running it on a site
- [Validating a Rock release](docs/validating-a-release.md): steps for supporting another release, including jumps between versions
- Test data for [v17](test-data/v17/README.md), [v18](test-data/v18/README.md) and [v19](test-data/v19/README.md): the test databases and what they contain
- [Decisions](docs/decisions.md): what was decided, and what is still open

## Keep secrets out of this repository

Never commit keys, key files, `web.config` files, database backups, or scan reports from a real site.
