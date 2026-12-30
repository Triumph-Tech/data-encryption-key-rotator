# Runbook

Steps for rotating `DataEncryptionKey` on one Rock site.

**Rock is offline the whole time.** Stop it before step 1 and don't start it until step 4 says so. The database then can't change between the scan, the rehearsal and the real run, so each step's results still apply to the next.

If the tool stops partway, see "If it stops partway" in the [design](design.md).

## Confirm for each site

- [ ] Whether the site has web farm servers or a separate job service.
- [ ] How the site is deployed, and whether a deployment replaces `web.config`. If it does, change that first, or it will put the old key back after the rotation.
- [ ] Which plugins are installed, and whether any encrypt data.
- [ ] Whether history is enabled on any encrypted attributes.
- [ ] Whether the database login can create tables, and see other sessions.
- [ ] Every kiosk, and every integration that uses IdKeys.
- [ ] How to keep outside users out during the final checks, such as a firewall rule or IIS IP restrictions.

## Step 1: Take Rock offline and back it up

1. Stop IIS on every web server, and any separate Rock job service. Make sure they won't start again on their own, such as after a restart. Pause automatic deployments too.
2. Close everything else that uses the database, including SQL Server Management Studio, reports and integrations that connect to it directly.
3. Take a full database backup, and copy `web.config` to a secure place outside the website. This is the backup to restore if anything goes wrong, so **keep it until after sign-off**.

If anything writes to the database after this, start again from the backup in this step.

## Step 2: Rehearse on a copy

1. Restore the backup as a new database. This also proves that the backup can be restored.
2. Create a rehearsal folder that uses it. **Never rehearse with `--rock` set to the real website folder**, because the tool changes whichever database that folder uses.

   ```powershell
   DataEncryptionKeyRotator.exe create-rehearsal --rock C:\inetpub\wwwroot --folder D:\rehearsal\site --database RockRehearsal
   ```

   Leave out `--database` if the copy needs a different server or login, which is likely with Azure SQL. The tool then asks for a whole connection string. The login needs the same permissions on the copy as on the real database.
3. Do a full scan, and answer convert or ignore for each unknown location.

   ```powershell
   DataEncryptionKeyRotator.exe scan --rock D:\rehearsal\site --run-file D:\rehearsal\full.json
   ```

4. Do a dry run, and review every problem in its log.

   ```powershell
   DataEncryptionKeyRotator.exe run --dry-run --rock D:\rehearsal\site --run-file D:\rehearsal\full.json
   ```

5. Do the real thing on the copy. Check that the database name it shows is the copy's before typing `yes`. Record how long it takes, and review the summary and problem rows.

   ```powershell
   DataEncryptionKeyRotator.exe run --rock D:\rehearsal\site --run-file D:\rehearsal\full.json --key-file D:\rehearsal\key.json
   ```

`BadIdKey` problems in AI chat anchors and in the Notes and Notification Message List filters are usually harmless. They refer to a person, group or type that has since been deleted.

Fix or accept every problem before going on. The rehearsal makes its own new key. **Don't use its key file for the real run.**

## Step 3: Convert the real database

1. Create a folder outside the website for the key file and logs, such as `D:\rotation`. Then do a quick scan of the real database, using the rehearsal's run file. The data is the same, so it should ask nothing new. If it does, find out what changed.

   ```powershell
   DataEncryptionKeyRotator.exe scan --rock C:\inetpub\wwwroot --from D:\rehearsal\full.json --run-file D:\rotation\final.json
   ```

2. Do a dry run with the new run file. It should have the same totals and problems as the rehearsal.

   ```powershell
   DataEncryptionKeyRotator.exe run --dry-run --rock C:\inetpub\wwwroot --run-file D:\rotation\final.json
   ```

3. Start the real run. Confirm that Rock is not running and that the database is backed up. Don't delete or move the key file until the rotation is finished. If it stops for any reason, **keep Rock offline** and run the same command again. It also stops if anything is connected to the database. Azure SQL can have connections of its own, so there it lists them and asks.

   ```powershell
   DataEncryptionKeyRotator.exe run --rock C:\inetpub\wwwroot --run-file D:\rotation\final.json --key-file D:\rotation\key.json
   ```

4. Review the summary and problem rows, then confirm the `web.config` update.
5. On a web farm, run `update-config` on each of the other servers. Each one needs the key file, so copy it securely and delete the copy afterward.

   ```powershell
   DataEncryptionKeyRotator.exe update-config --rock C:\inetpub\wwwroot --key-file D:\rotation\key.json
   ```

## Step 4: Bring Rock back

1. Turn on the restriction that keeps outside users out.
2. Start IIS on **one** server and run the checks below.
3. If the checks pass, bring the other servers back, then allow outside users in. **This is the point of no return for rolling back.**

## Checks before reopening

If a check fails and can't be fixed quickly, roll back.

- Log in with a normal account.
- View an SSN or Encrypted Text value on a test person.
- Send a test email and a test text message.
- Make a small test payment and confirm the gateway connects.
- Open a scanned check and a signed document.
- Open a file in cloud storage, if used.
- Log in to an app that uses Rock for sign-in, if used.
- Set up one kiosk of each type.
- Open mobile check-in, if used, and confirm it loads its areas and kiosk.
- Complete a test registration that needs a signature, if used.

## Afterward

1. Run the **Update Persisted Attribute Values** job in Rock, and check that it finishes without errors. It rebuilds the display copies of the converted settings and may take a while on a large database. `status` shows how many are left.
2. Set up the remaining kiosks and update IdKey integrations.
3. Make a secure backup of the new `web.config`. The encrypted data can't be read without its key, and database backups don't include it.
4. Store the old key offline, because older backups need it. Keep it out of `web.config`.
5. Turn deployments back on. After the first one, run `status` on each server, and check that `web.config` still has the new key.
6. Rotate `machineKey` and the database login again if the site was public with the old `DataEncryptionKey` after they were last rotated.
7. Remove any temporary endpoint blocks once everything is confirmed.
8. Securely delete the rehearsal folder, everything in `D:\rehearsal` and the copied database, because they contain real keys and data.
9. Run `cleanup` and securely delete the key file, and the copy of the old `web.config` beside it on each server, after sign-off. `cleanup` works only after every location is converted, and it doesn't delete those files.

## If the old key comes back

A deployment, or a restored copy of `web.config`, can put the old key back after the rotation. Rock then can't read the converted data. If telemetry (observability) is on, newer Rock releases may not start at all, with this error:

> Metadata entry key not valid. Keys can only contain lowercase alphanumeric characters, underscores, hyphens and dots.

**Don't restore the database or run the rotation again.** The data is fine, and only `web.config` is wrong.

1. Stop IIS on every web server, so that Rock doesn't save anything with the old key.
2. Run `update-config` on each affected server, with the key file from the real run. It changes nothing if the key file is the wrong one.
3. Run `status` on each server. It should say that `web.config` has the new key. Then start IIS.
4. Stop the deployment from replacing `web.config` again.

`update-config` and `status` can't check the key after `cleanup`. If you have already run it, copy the key from your secure backup of the new `web.config`. The `web.config` backup beside the key file has the **old** key, so don't use that one.

If Rock ran for a while with the old key, anything it encrypted in that time can't be read with the new key. Find out what was saved before deleting the old key.

## Rolling back

Roll back only while the tool is running, or during the checks before outside users are allowed back in.

1. Stop IIS on every web server.
2. Restore the database backup.
3. Restore the old `web.config` on every web server that was changed. **Never restore only the database or only `web.config`.**
4. Start IIS, and confirm Rock works before allowing outside users in.

Rolling back puts the old key back into use. If that key was exposed, keep access restricted until the rotation succeeds.

After outside users are back, don't restore the backup, because new gifts, registrations and changes would be lost. Fix the specific problem instead, using the old key you kept.

## What will still break

Tell the site about these before starting.

- Kiosks need to be set up again.
- Unsubscribe, view-in-browser and personalized links in messages already sent stop working.
- Bookmarks and integrations that use IdKeys stop working.
- Anonymous visitor tracking and personalization reset.
- Some saved list filters go back to their defaults.
- People signed in to other apps through Rock may need to sign in to them again.
- AI chats started before the rotation may not find records they mentioned earlier. New chats are fine.
- Logins in progress must be restarted. So must registrations, except those waiting on an external payment page, which are converted.
