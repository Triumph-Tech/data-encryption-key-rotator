# Validating a Rock release

Follow these steps when a site needs the tool and its Rock release isn't supported yet. They are written for someone who hasn't touched this repository in a year or more.

**How much to do depends on what the release stores.** You can jump from any release to any other, such as from 17.14.1 to 21.7, but the review covers every release in between.

- **Full validation:** a release that stores something new, or stores it in a new format. It is tested on a database with sample data (step 7).
- **Quick check:** a release that stores the same things in the same way as a validated one. It needs only a sample file and the check with Rock (step 6). Encrypting a setting that the profile already covers doesn't count as new.

## What to expect

| What changed since the last validated release | Work |
|-|-|
| Nothing relevant | Add the release to the profile and generate its sample file |
| A new place that stores encrypted values or IdKeys | Also add a profile entry and a test example |
| A new way to store or encrypt values | Also write new code and tests |
| A new major version | Also check the assumptions in step 4 and create its profile and test database |

## Validated releases

| Release | Compared with | Date | Rock commit | Test database backup | Notes |
|-|-|-|-|-|-|
| 19.12.0 | 19.11.0 | 2026-12-30 | `c03204cba9` | None needed | No changes to encryption or saved values. Rock only tightened permission checks |
| 19.10.0 | 19.9.0 | 2026-12-30 | `d0865e7dad` | None needed | No new locations. Rock encrypts more settings at startup. Its encryption code is the same as 19.11.0 |
| 19.9.0 | 19.8.1 | 2026-12-30 | `38d6ade699` | None needed | No new locations. Rock encrypts some existing plain-text settings at startup |
| 19.8.1 | 19.11.0 | 2026-12-30 | `85705ceb0b` | None needed | Stores more than 19.7.0: purpose-specific signatures and matrix keys, and more encrypted settings. All of it is in the 19.11.0 validation |
| 19.7.0 | 19.6.0 | 2026-12-30 | `e6d10b283d` | None needed | No new locations. Purpose-specific encryption was added, but only for values that aren't saved |
| 19.6.0 | 19.5.0 | 2026-12-30 | `a69e442c13` | None needed | No changes to encryption or saved values |
| 19.5.0 | 19.4.4 | 2026-12-30 | `527fb66137` | None needed | No changes to encryption or saved values |
| 19.4.4 | 19.3.4 | 2026-12-30 | `0b7c691501` | None needed | No new encrypted values. The Connected Services settings are plain text |
| 19.3.4 | 19.2.0 | 2026-12-30 | `615fe5c8cf` | None needed | No new locations. Rock encrypts the sign-in tokens it gives to other apps, which aren't saved |
| 19.2.0 | 19.1.8 | 2026-12-30 | `b4aee4df15` | None needed | No changes to encryption or saved values |
| 19.1.8 | 19.11.0 | 2026-12-30 | `7f48bfbe3f` | In SQL Server's backup folder on the developer PC | Run on a 19.1.8 test database, and Rock read the results. Nothing is saved that 19.11.0 doesn't also save. A person approved the list of saved IdKeys on 2026-12-30 |
| 19.11.0 | 17.14.1 | 2026-12-29 | `44ec44c645` | In SQL Server's backup folder on the developer PC | Run on the v19 test database, and Rock read the results. A person approved the list of saved IdKeys on 2026-12-30 |
| 18.11.0 | 18.10.1 | 2026-12-30 | `17f2910583` | None needed | No changes to encryption or saved values. Rock only tightened permission checks |
| 18.10.1 | 18.9.0 | 2026-12-30 | `839251e854` | In SQL Server's backup folder on the developer PC | Run on an 18.10.1 test database, and Rock read the results. Same encrypted settings as 19.11.0. Also covers what 18.8.1 added. A person approved the list of saved IdKeys on 2026-12-30 |
| 18.9.0 | 18.8.1 | 2026-12-30 | `186d269d00` | None needed | No new locations. Rock encrypts some existing plain-text settings at startup |
| 18.8.1 | 18.10.1 | 2026-12-30 | `ab75696761` | None needed | Stores more than 18.7.0: purpose-specific signatures and matrix keys, and an encrypted `OpenIdConnectRsaKeys`. All of it is in the 18.10.1 validation |
| 18.7.0 | 18.6.0 | 2026-12-30 | `b64bbb62f6` | None needed | No new locations. Purpose-specific encryption was added, but only for values that aren't saved |
| 18.6.0 | 18.5.0 | 2026-12-30 | `94a9982c5c` | None needed | No changes to encryption or saved values |
| 18.5.0 | 18.4.1 | 2026-12-30 | `aba3dfbf09` | None needed | No changes to encryption or saved values |
| 18.4.1 | 18.3.5 | 2026-12-30 | `66d8ecbb4c` | None needed | No changes to encryption or saved values |
| 18.3.5 | 18.2.4 | 2026-12-30 | `350116c4b1` | In SQL Server's backup folder on the developer PC | Run on an 18.3.5 test database, and Rock read the results. Adds the Notification Message List filter. A person approved the list of saved IdKeys on 2026-12-30 |
| 18.2.4 | 18.1.0 | 2026-12-30 | `efa66fe5aa` | In SQL Server's backup folder on the developer PC | Run on an 18.2.4 test database, and Rock read the results. New values use the v2 format. A person approved the list of saved IdKeys on 2026-12-30 |
| 18.1.0 | 17.14.1 and 19.1.8 | 2026-12-30 | `f8e5bcf161` | In SQL Server's backup folder on the developer PC | Run on an 18.1.0 test database, and Rock read the results. Treated as the first final 18.x release. Adds AI chat anchors. A person approved the list of saved IdKeys on 2026-12-30 |
| 17.15.0 | 17.14.1 | 2026-12-30 | `fbb56c7a24` | None needed | No changes to encryption or saved values. Rock only tightened permission checks |
| 17.14.1 | First release | 2026-12-23 | `54123e3320` | In SQL Server's backup folder on the developer PC | Run on the v17 test database, and Rock read the results |
| 17.13.0 | 17.14.1 | 2026-12-23 | `a10b708a74` | None needed | No new locations. Rock 17.13.0 leaves more settings as plain text |

The source review (step 3) is already done for every final release from 17.1.5 to 17.15.0, and for all of 18.x and 19.x up to 18.11.0 and 19.12.0. To add one of these, start at step 5. The [v19 data inventory](data-inventory/v19.md) lists which ones need a full validation.

## What you need

- The site's **exact** release, from the file version of `bin\Rock.Version.dll`, such as `21.7.0`.
- Rock's source code with all release tags. Run `git fetch --tags` first.
- A built copy of that exact release, including its `bin` folder.
- For a new major version or a new location, the closest earlier test database backup **and its `web.config`**. The backup can't be decrypted without the key in that file.

Rock's source and the built copy are only read. Never commit a real key, a `web.config` or a database backup to this repository.

## Step 1: Confirm the tool still works

Before changing anything, build the tool and run all its tests. If something fails because of an old library or .NET version, fix that first, in its own commit. Don't drop support for an older Rock version to fix it.

## Step 2: Choose what to compare with

Compare with the closest validated release **in the same major version**. If there isn't one, use the newest validated release from the closest earlier major version.

Then compare **every release tag in between**, not only the first and last. Rock may have started saving something in 18.3 and stopped in 19.1. A site on 21.7 could still have that data, but comparing only 17.14.1 with 21.7 would miss it.

| Validated so far | Site is on | Compare with | Tags to include |
|-|-|-|-|
| 17.14.1 | 17.15.0 | 17.14.1 | 17.x after 17.14.1, up to 17.15.0 |
| 17.14.1 | 18.10.1 | 17.14.1 | All later 17.x, then 18.x up to 18.10.1 |
| 17.14.1 | 21.7.0 | 17.14.1 | All later 17.x, all 18.x, 19.x and 20.x, then 21.x up to 21.7.0 |
| 17.14.1 and 21.7.0 | 18.10.1 | 17.14.1 | All later 17.x, then 18.x up to 18.10.1 |
| 18.10.1 | 18.3.5 | 18.10.1 | 18.x from 18.3.5 to 18.10.1 |

**Don't assume a higher version number is newer.** Rock adds the same change to several major versions at different times. These are real examples:

| Change | 17.x | 18.x | 19.x |
|-|-|-|-|
| New v2 encryption format | Not added | 18.2.0 | Before the first 19.0 alpha |
| Purpose-specific encryption | 17.11.0 | 18.7.0 | 19.7.0 |
| Registration signatures use it | 17.12.0 | 18.8.0 | 19.8.0 |
| Settings encrypted at startup | 17.13.0 | 18.9.0 | 19.9.0 |

An 18.3 site has v2 encryption but not the changes from 17.12. Record a separate "introduced in" release for each major version.

## Step 3: Review the source

Run the comparison script on the tags from step 2. For each tag, it lists what was added, changed or removed in:

- `Rock/Security/Encryption.cs`, `Rock/Utility/IdHasher.cs` and the Hashids library version
- every call to Rock's encryption and decryption methods
- `Rock/Utility/SecretAttributeEncryptor.cs`, the list of settings Rock encrypts at startup
- C# objects saved as JSON, including Additional Settings, system settings, global attributes, block settings and model columns
- code that saves or decodes IdKeys

Then review what it found:

1. For each new or changed encryption call, follow the value to where it is saved. Values used only in links, cookies or page state don't need converting.
2. Look inside saved objects, including JSON inside JSON.
3. For each new IdKey, find out whether it is saved to the database and which table it refers to.
4. Find the first release in **each major version** that has the change. Use release tags, not commit dates, because changes are copied between branches.
5. Check that Rock still uses the same columns to mark display copies as out of date, and that its job still rebuilds them.
6. Check that nothing decrypts what is saved in the profile's skipped columns, other than links in sent messages.

Claude can do the first pass. **A person must then review the list of saved IdKeys.** The unknown data scan finds missed encrypted values, but nothing in the tool can find a missed IdKey.

**Result:** an updated file in [data-inventory](data-inventory/), with what was reviewed. A new major version gets its own file that lists only the differences from the earlier one, including anything found in major versions that were skipped.

## Step 4: Check the tool's assumptions

Do this for every new major version. For a dot release, check only what the comparison shows has changed.

- [ ] `DataEncryptionKey` and old keys are still in `web.config`, with the same names and format.
- [ ] `bin\Rock.Version.dll` still exists, and its file version is the exact release.
- [ ] Rock still uses SQL Server, and `web.config` still leads to the connection string.
- [ ] The key derivation, encryption formats and IdKey settings match the profile.
- [ ] Rock still runs on .NET Framework, so the helper can load its files.
- [ ] The operator can still take Rock offline as the runbook describes.

**Expect the .NET item to change in a later version.** Rock's `develop` branch already has code for running on newer .NET, where the key doesn't come from `web.config`. If any item fails, update the design and get it reviewed before writing code.

## Step 5: Update the profile

1. Add the release to the profile's list of supported releases. For a new major version, create a profile that builds on the closest earlier one.
2. Add an entry for each new location, with its rows, shape, kind and "introduced in" releases.
3. Keep every older entry and format. Upgraded sites can still have that data.

Add a new shape or kind only if a real Rock value needs one. If you need version checks outside a profile, stop and rethink the approach.

**Validating one release doesn't support the ones around it.** After adding 21.7.0, the tool still refuses 21.6.0 and all of 20.x until each is validated. Most of the review is already done by then, so adding them is quick.

## Step 6: Create the sample file and check it with Rock

A separate **helper program**, `tools/RockSamples`, loads `Rock.dll` and its dependencies from the release's `bin` folder and uses made-up keys. It is never part of the shipped tool, which has no reference to Rock.

1. **Create the sample file.** The last folder's name must be the exact release.

   ```powershell
   dotnet run --project tools/RockSamples -- create C:\path\to\RockWeb\Bin test-data\v21\21.7.0
   ```

   Rock encrypts the samples, and `encryption.json` contains:
   - encrypted text, with the key, IV and original text
   - purpose-specific values, if the release has them
   - Ids and their IdKeys
   - values from old keys, and damaged values
   - both encryption formats, from 18.2.0 on
2. **Have Rock read the tool's output.** The tool converts every sample to a new key, and encrypts 2,000 random values. The helper then gives Rock only the new key and confirms that it reads each one correctly. It also converts 1,000 made-up notes, and confirms that Rock finds the same people mentioned and that nothing else in them changed. The result is saved in `rock-reads-tool.json`.

   ```powershell
   dotnet run --project tools/RockSamples -- check C:\path\to\RockWeb\Bin test-data\v21\21.7.0
   ```

   This is needed once per release, because the unit tests cover later changes to the tool.

3. **Run all the tests.** They find the new file on their own, and fail if a supported release has no sample file.

**Unit tests use only the sample files**, so they never need Rock's source, compiled files or a database. They check both directions:

- **Reading:** the tool decrypts Rock's values to exactly the same text.
- **Writing:** given the same key, IV and text, the tool produces exactly the same encrypted text. The IV is the only random part of either format. Real runs always use a new random IV.

Sample files are never replaced. If one is wrong, find out why before deleting it.

### Building only what the helper needs

The helper needs `Rock.dll` and the libraries beside it, not a working website. With Visual Studio installed, building one project is enough, and it doesn't need Node. Use a separate copy of Rock's source with the release tag checked out.

```powershell
$solution = "/p:SolutionDir=C:\RockBuild\"
MSBuild.exe Rock\Rock.csproj /t:Restore /p:RestorePackagesConfig=true $solution
MSBuild.exe Rock\Rock.csproj /t:Build /p:Configuration=Debug $solution
```

Then use `C:\RockBuild\Rock\bin\Debug` as the `bin` folder, or its `net472` folder if there is one.

## Step 7: Test on a database

| Situation | What to do |
|-|-|
| Dot release with no new locations or formats | Skip this step |
| New location or format in the same major version | Restore that version's test database, upgrade it to the release, and add examples of the new data |
| New major version | Restore the closest earlier test database, upgrade it to the release, and add examples of the new data |

**Upgrade the old test database instead of starting fresh.** It then has data saved by both the old and new versions, as a real upgraded site would.

1. Restore the database and put its `DataEncryptionKey` in the new site's `web.config`.
2. Start Rock so it upgrades the database. Starting Rock also encrypts some plain-text settings, so update the manifest to match.
3. Add an example of each new location through Rock itself, not with SQL, and add it to the manifest.
4. Back up the database and its `web.config` **before** testing the tool. Keep them somewhere private.
5. Run a full `scan`, `run --dry-run`, then `run`. Compare the results with the manifest, as `RockDatabaseTests` does, and complete the checks in the [runbook](runbook.md).

The [v17](../test-data/v17/README.md) and [v19](../test-data/v19/README.md) test data show how the test databases and manifests were made. The v19 one is the better example for an upgrade.

## Step 8: Finish

- [ ] All tests pass for **every** supported release, not only the new one.
- [ ] A person has reviewed the changes to the inventory and profile, especially saved IdKeys.
- [ ] The table under "Validated releases" has a new row, including where the backup is kept.
- [ ] The supported versions in the [README](../README.md) match the profiles.
- [ ] Any choice that affects other versions is in [decisions](decisions.md).
- [ ] A new version is released. See [Releasing](../README.md#releasing).

The site still needs its own full scan, dry run and rehearsal from the [runbook](runbook.md). Validation shows that the tool works with that Rock release. It doesn't show what plugins or custom work have stored on that site.

## Keeping this small

- **Do a full validation only when the profile changes.** Other releases need only the quick check.
- **Keep one test database per full validation**, not one per dot release.
- **Build the comparison script with the first version of the tool.** Without it, every step 3 is manual.
- **Keep differences between Rock versions in profiles**, never in the shared engine.
- **Never add an option to skip the release check.** In an emergency, follow these steps instead.
