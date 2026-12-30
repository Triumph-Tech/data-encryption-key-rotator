# Rock v19 test databases

Two copies of the [v17 test database](../v17/README.md), one upgraded to Rock 19.1.8 and one to 19.11.0. Each has examples of everything in [the v19 data inventory](../../docs/data-inventory/v19.md) that its release saves. They have values saved by both versions, as a real upgraded site would.

| Rock version | Database | Expected results |
|-|-|-|
| 19.1.8, commit `7f48bfbe3f` | `Rock-v19.1.8-rotation` | [19.1.8/manifest.json](19.1.8/manifest.json) |
| 19.11.0, commit `44ec44c645` | `Rock-v19-rotation` | [19.11.0/manifest.json](19.11.0/manifest.json) |

**Keep a private copy of the site's `web.config` with each backup.** The data can't be decrypted without its `DataEncryptionKey`. The key is not in any file in this folder.

## What is in them

Each `manifest.json` lists only the items that its release added or changed: 30 for 19.1.8 and 36 for 19.11.0. **An item here replaces every v17 item for the same row.** All other items in the v17 manifest still apply. These v17 rows are replaced:

- `StoreOrganizationKey` and one attribute default were saved again in the v2 format.
- `Mailgun APIKey` was plain text, and 19.11.0 encrypted it at startup.

19.1.8 has no Connected Services settings or purpose-specific encryption, and it leaves the Google server key as plain text. Its registration signatures use normal encryption.

Rock's own classes saved every example, using a temporary page on the test site. Nothing was written with SQL. Connecting to Spark's services wasn't possible, so on 19.11.0 the three Connected Services settings were saved with the same methods Rock uses, but with made-up contents. The registration sessions are copies of sessions that 17.14.1 saved, with their values encrypted again by the newer release.

## Check it

This needs PowerShell 7, the site's folder and Windows access to the database. It changes nothing, and works before and after a rotation.

```powershell
pwsh -File scripts/verify.ps1 -RockWeb C:\path\to\RockWeb -Release 19.11.0
```

The site's own `Rock.dll` reads every item marked to convert, with the key in `web.config`. It had no problems, both before and after a rotation: 177 items on 19.11.0 on December 29, 2026, and 170 on 19.1.8 on December 30, 2026. On both, 10 of them are purpose-specific values from Rock 17, which Rock 19 doesn't read. For those, it checks that the result is the same before and after.

## How they were made

1. Restore the v17 backup with the name in the table above, and use the same `DataEncryptionKey` in the new site.
2. Start Rock, which upgrades the database.
3. Run `01-add-data.ps1` with `-Step beforeRestart`, and restart the site. 19.11.0 then encrypts the Google server key.
4. Run it with `-Step add`, `-Step mentions` and `-Step sideEffects`, each with its own `-OutFile`.
5. Run `02-build-manifest.ps1` with `-Release` and those three files.
6. Stop Rock and back up the database and `web.config` before testing the tool.

`01-add-data.ps1` copies `KeyRotationTestData.ashx` into the site and removes it again. **Never put that file on a real site.** It refuses requests from other computers and any database not in the table above.
