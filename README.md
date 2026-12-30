# Data Encryption Key Rotator

A command-line tool that replaces a Rock RMS site's `DataEncryptionKey`, re-encrypts the stored data that depends on it, and updates `web.config`.

**Status:** In progress. The encryption and IdKey code matches Rock 17.13.0, 17.14.1 and 19.11.0, and all the commands work: `scan`, `run --dry-run`, `run`, `update-config`, `status`, `cleanup` and `create-rehearsal`. `run` has been tested on made-up databases and on Rock 17.14.1 and 19.11.0 test sites, but not on a real site or on Azure SQL.

## Supported Rock versions

| Rock version | Status |
|-|-|
| 17.13.0 | Encryption and IdKeys checked with Rock's own code. Not yet run on a 17.13.0 site |
| 17.14.1 | Also run on a full test site |
| 19.11.0 | Also run on a full test site. A person still needs to review its list of saved IdKeys |

The data inventories for [v17](docs/data-inventory/v17.md) and [v19](docs/data-inventory/v19.md) list what is converted.

Each new release, including dot releases, must be validated before it is supported. See [Validating a Rock release](docs/validating-a-release.md). Adding a version never removes an older one. Dropping a version is a deliberate choice, recorded in [decisions](docs/decisions.md).

## Before you use it

- Rock must be offline while data is converted.
- You need a full database backup that has been tested.
- Some links, kiosks and integrations will need attention afterward. See "What will still break" in the [runbook](docs/runbook.md).

## Building

You need the .NET SDK, and Docker for the tests that use SQL Server. Testcontainers starts and removes the SQL Server container, and those tests are skipped if Docker isn't running. Run these from the root of the repository:

```powershell
dotnet build
```

```powershell
dotnet test
```

Two more tests compare the scan and conversion with the [v17](test-data/v17/README.md) or [v19](test-data/v19/README.md) test database. They only read, and are skipped unless you name the website folder that uses one of them:

```powershell
$env:KEY_ROTATOR_TEST_ROCK = 'C:\path\to\RockWeb'; dotnet test
```

| Folder | Contents |
|-|-|
| `src` | The tool |
| `tools/RockSamples` | The helper that compares the tool with a real Rock release. It is never shipped |
| `tests` | Automated tests. They don't need Rock |
| `test-data` | Samples made by Rock, and details of the test database |

## Documentation

- [Design](docs/design.md): how it changes data, resumes and verifies its work
- Data inventories for [v17](docs/data-inventory/v17.md) and [v19](docs/data-inventory/v19.md): exactly what is converted
- [Runbook](docs/runbook.md): steps for running it on a site
- [Validating a Rock release](docs/validating-a-release.md): steps for supporting another release, including jumps between versions
- Test data for [v17](test-data/v17/README.md) and [v19](test-data/v19/README.md): the test databases and what they contain
- [Decisions](docs/decisions.md): what was decided, and what is still open

## Keep secrets out of this repository

Never commit keys, key files, `web.config` files, database backups, or scan reports from a real site.
