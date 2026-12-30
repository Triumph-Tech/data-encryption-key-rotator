# Rock v19 test database

The [v17 test database](../v17/README.md), upgraded to Rock 19.11.0, with examples of everything in [the v19 data inventory](../../docs/data-inventory/v19.md). It has values saved by both versions, as a real upgraded site would.

| Item | Value |
|-|-|
| Database | `Rock-v19-rotation` |
| Rock version | 19.11.0, commit `44ec44c645` |

**Keep a private copy of the site's `web.config` with the backup.** The data can't be decrypted without its `DataEncryptionKey`. The key is not in any file in this folder.

## What is in it

`manifest.json` lists only the 36 items that 19.11.0 added or changed. **An item here replaces every v17 item for the same row.** All other items in the v17 manifest still apply. Three v17 rows are replaced:

- `Mailgun APIKey` was plain text, and Rock encrypted it at startup.
- `StoreOrganizationKey` and one attribute default were saved again in the v2 format.

Rock's own classes saved every example, using a temporary page on the test site. Nothing was written with SQL. Connecting to Spark's services wasn't possible, so the three Connected Services settings were saved with the same methods Rock uses, but with made-up contents. The registration sessions are copies of sessions that 17.14.1 saved, with their values encrypted again by 19.11.0.

## Check it

This needs PowerShell 7, the site's folder and Windows access to the database. It changes nothing, and works before and after a rotation.

```powershell
pwsh -File scripts/verify.ps1 -RockWeb C:\path\to\RockWeb
```

The site's own `Rock.dll` reads every item marked to convert, with the key in `web.config`. On December 29, 2026 it checked 177 items with no problems, both before and after a rotation. 10 of them are purpose-specific values from Rock 17, which Rock 19 doesn't read. For those, it checks that the result is the same before and after.

## How it was made

1. Restore the v17 backup as `Rock-v19-rotation`, and use the same `DataEncryptionKey` in the 19.11.0 site.
2. Start Rock, which upgrades the database.
3. Run `01-add-data.ps1` with `-Step beforeRestart`, and restart the site. Rock then encrypts the Google server key.
4. Run it with `-Step add`, `-Step mentions` and `-Step sideEffects`, each with its own `-OutFile`.
5. Run `02-build-manifest.ps1` with those three files.
6. Stop Rock and back up the database and `web.config` before testing the tool.

`01-add-data.ps1` copies `KeyRotationTestData.ashx` into the site and removes it again. **Never put that file on a real site.** It refuses requests from other computers and any other database name.
