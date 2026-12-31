# Changelog

The release notes for each version are its section below, exactly as written.

- **The middle number** goes up when a Rock version is added.
- **The last number** goes up for fixes.

Every section must list all the Rock versions that version supports, grouped by major version.

**What to list:** only changes that someone running the tool would notice or need to act on, such as new Rock versions, different results or messages, fixes to problems they could hit, and important runbook changes. Leave out tests, build changes and internal cleanup.

**Changes merged before a release** go in a `## Next version` section at the top. Add it with the first change worth listing. When you release, replace the heading with the version number and add the list of Rock versions.

## 1.3.0

Adds support for Rock 17.15.0, 18.11.0 and 19.12.0.

**Supported Rock versions:**

* v17: 17.13.0, 17.14.1, 17.15.0
* v18: 18.1.0, 18.2.4, 18.3.5, 18.4.1, 18.5.0, 18.6.0, 18.7.0, 18.8.1, 18.9.0, 18.10.1, 18.11.0
* v19: 19.1.8, 19.2.0, 19.3.4, 19.4.4, 19.5.0, 19.6.0, 19.7.0, 19.8.1, 19.9.0, 19.10.0, 19.11.0, 19.12.0

The runbook now explains how a deployment can put the old key back, and what to do if it happens.

Read the [runbook](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.3.0/docs/runbook.md) before you start, and the [known gaps](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.3.0/README.md#known-gaps). Always rehearse on a copy of the site's database first.

## 1.2.0

Adds support for Rock 18.1.0, 18.2.4, 18.3.5, 18.4.1, 18.5.0, 18.6.0, 18.7.0, 18.8.1, 18.9.0 and 18.10.1.

**Supported Rock versions:**

* v17: 17.13.0, 17.14.1
* v18: 18.1.0, 18.2.4, 18.3.5, 18.4.1, 18.5.0, 18.6.0, 18.7.0, 18.8.1, 18.9.0, 18.10.1
* v19: 19.1.8, 19.2.0, 19.3.4, 19.4.4, 19.5.0, 19.6.0, 19.7.0, 19.8.1, 19.9.0, 19.10.0, 19.11.0

Read the [runbook](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.2.0/docs/runbook.md) before you start, and the [known gaps](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.2.0/README.md#known-gaps). Always rehearse on a copy of the site's database first.

## 1.1.0

Adds support for Rock 19.1.8, 19.2.0, 19.3.4, 19.4.4, 19.5.0, 19.6.0, 19.7.0, 19.8.1, 19.9.0 and 19.10.0.

**Supported Rock versions:**

* v17: 17.13.0, 17.14.1
* v19: 19.1.8, 19.2.0, 19.3.4, 19.4.4, 19.5.0, 19.6.0, 19.7.0, 19.8.1, 19.9.0, 19.10.0, 19.11.0

**Fixed:** `scan` refused any database with a dot in its name, and wrongly blamed the login in `web.config`. It stopped before changing anything.

Read the [runbook](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.1.0/docs/runbook.md) before you start, and the [known gaps](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.1.0/README.md#known-gaps). Always rehearse on a copy of the site's database first.

## 1.0.0

The first release. It replaces the `DataEncryptionKey` of a Rock site, converts the data that depends on it, and updates `web.config`.

**Supported Rock versions:** 17.13.0, 17.14.1, 19.11.0

Read the [runbook](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.0.0/docs/runbook.md) before you start, and the [known gaps](https://github.com/Triumph-Tech/data-encryption-key-rotator/blob/v1.0.0/README.md#known-gaps). Always rehearse on a copy of the site's database first.
