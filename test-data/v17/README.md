# Rock v17 test database

A Rock 17.14.1 database with made-up data in every location listed in `docs/data-inventory/v17.md`. It is for testing the key rotation tool.

| Item | Value |
|-|-|
| SQL Server | `localhost`, default instance |
| Database | `Rock-v17` |
| Rock version | 17.14.1, from the file version of `RockWeb\Bin\Rock.Version.dll` |
| Source | `hotfix-17.14`, commit `54123e3320` |

**Keep a private copy of the site's `web.config` with the backup.** The data can't be decrypted without its `DataEncryptionKey`. The key is not in any file in this folder.

## What is in it

`manifest.json` lists 206 items: 143 to convert, 37 to leave alone and 26 to report. Each one has its table, column, row, path inside the value, format, expected text or Ids, how it was made and what the tool should do.

- **Hashes.** Every encrypted item has the length and SHA-256 of its text (UTF-8). The text itself is included only when it is 300 characters or shorter.
- **Hidden text.** The site's own signing key and Rock's sample check data have a hash and length only.
- **Problem rows.** For items with format `text`, the expected text is the stored value, which must not change.
- **Methods.** `rock` means Rock saved the row. `rockStartup` means Rock encrypted it while starting. `sql` means a script wrote it. For attribute values saved through REST v2, the site's own `Rock.dll` encrypted the value first.

| Area | Examples |
|-|-|
| Model columns | All six, with NULL, empty, Unicode and longest possible values |
| Attributes | Encrypted Text and SSN on people, a group, a campus, a workflow, registrants and matrix rows, with defaults and history |
| Settings | Power BI, gateways, all listed system settings, seven settings encrypted at startup, three left as plain text |
| Registration sessions | 14, including one waiting on an external payment page and two in the format from before 17.12.0 |
| IdKeys | Seven saved check-in configurations, three Mobile Check-in blocks, five saved filters |
| Unknown locations | Eight tables starting with `_com_example_KeyRotation_` |

## Check it

These commands need PowerShell 7, the site's folder and Windows access to the database. Neither changes anything. Every script needs `-RockWeb`, the path to the site's `RockWeb` folder.

```powershell
pwsh -File scripts/verify.ps1 -RockWeb C:\path\to\RockWeb
```

It reads every item back twice, once with the site's `Rock.dll` and once with separate code written from the inventory. It also fails if an encrypted value is missing from the manifest. On December 23, 2026 it checked 206 items with no problems.

```powershell
pwsh -File scripts/scan-database.ps1 -RockWeb C:\path\to\RockWeb
```

It reads every text column in the database and counts values that contain `EAAAA` or an IdKey.

## Where the database differs from the inventory

### Led to design changes

The design and inventory now cover all of these. The rule numbers below refer to the earlier version of the display copy rules.

1. **Some display copies are HTML encoded.** Rules 1 and 2 don't match them, so rule 3 would leave old values behind. This affects `core_ChatConfiguration` and `SettingsJson` on saved check-in configurations.
2. **There are two ways to shorten the condensed HTML copy.** Text fields keep it at full length. `SettingsJson` is a Code Editor field, which shortens it first and then HTML encodes it.
3. **IdKeys can be in `AttributeValueHistorical`.** If history is on for an IdKey setting, both `Value` and `ValueFormatted` hold them. History is off by default for these settings.
4. **The `IndexRockSite` job's `Password` is missed.** Rock encrypts it at startup, but Attribute 2097 is a plain Text field. Its four display copies hold the encrypted value too.
5. **Display copies can hold an older encrypted value.** From reading the code, before 17.12.0 Rock didn't refresh them when a system setting was saved. Rule 3 would leave them. `StoreOrganizationKey` has this case, made with SQL.

### Answers to open questions

- **Column types.** The three `FinancialPaymentDetail` columns are `nvarchar(256)`. Everything else in the inventory is `nvarchar(max)`, including display copies. The longest card name that fits is 159 bytes. `PersonPreference.Key` is `nvarchar(250)`.
- **How copies are shortened.** Values over 100 characters keep the first 97, are cut back to the last space if there is one, and end in `...`. A cut can fall in the middle of an IdKey.
- **IdKeys.** Saved check-in configurations and all three Mobile Check-in settings really are saved as IdKeys. Rock saves whatever it is sent, without checking it.
- **Payment sessions.** The purposes and paths in the inventory are right, and Rock reloads the test session with its signature.
- **Analytics tables.** The scan found no encrypted values in them. No encrypted test attribute was marked for analytics, so this is not proof.

### Good to know

- Values in Encrypted Text and SSN fields may not be encrypted, so the tool checks the format of each one and leaves plain text alone.
- For Encrypted Text, `AttributeValueHistorical.ValueFormatted` is NULL. For SSN it is masked.
- Saving one attribute can copy another attribute's encrypted default to that record, so many rows can hold exactly the same encrypted value.
- `core_ObservabilityEndpointHeaders` didn't exist in this database until observability settings were saved.
- Saved filter names start with `block-{Id}-` before the IdKey.
- Harmless matches already in the database: `ExceptionLog.Cookies` and `ServerVariables` (7 rows each), `Interaction.InteractionData` (1) and `DefinedType.HelpText` (3).

## Before you use a restored copy

- **Starting Rock changes the data.** The `Mailgun APIKey` item is plain text on Rock's startup list. If Rock starts before the tool runs, Rock encrypts it and its expected action becomes `convert`.
- **Registration sessions expire** on December 24, 2026. From the inventory, Rock deletes them 30 days after that. Jobs don't run inside this site, but another setup might run them.
- **Some components were already active**, such as SmartyStreets and Checkr. Block network access before using address lookup or background checks in a copy.

## Gaps

- **Old keys.** Nothing was encrypted with an old key, because that needs a `web.config` change.
- **Ambiguous values.** There is no value that two keys can both read, for the same reason.
- **Chat.** The chat API key is blank, so chat stays off and Rock never contacts the chat service.
- **Large volumes.** There are no large tables. This could be a second stage.
- **Saved filters.** There is none for content library items, because the test page has no such block.
- **Older releases.** The two sessions in the older format were made with SQL from a session that 17.14.1 saved, not by an older release.

## Changes to existing data

- Two SmartyStreets settings now hold fake values. The originals were not kept.
- Admin, people 5 to 22, group 126 and campus 1 have test attribute values. The chat and observability settings were also changed.
- Page 871 and its blocks, two registration templates and the test attributes were added.
- 80 temporary permissions were added and then removed.

## Scripts

The scripts in `scripts/` ran in number order, with a site restart between 08 and 09. `01-setup.ps1` adds the temporary permissions and `90-cleanup.ps1` removes them. `state.json` holds the Ids that were created. To start again on a fresh database, delete `state.json` and `items.json` first. A full run from the start has not been tested, and several scripts use attribute Ids from this database.
