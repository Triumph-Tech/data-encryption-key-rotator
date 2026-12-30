# Rock v18 test databases

Four copies of the [v17 test database](../v17/README.md), each upgraded to a different Rock 18 release. Each has examples of everything in [the v18 data inventory](../../docs/data-inventory/v18.md) that its release saves, next to the values Rock 17 saved.

| Rock version | Database | Why it was tested | Expected results |
|-|-|-|-|
| 18.1.0, commit `f8e5bcf161` | `Rock-v18.1.0-rotation` | Treated as the first final release. New values use the v1 format | [18.1.0/manifest.json](18.1.0/manifest.json) |
| 18.2.4, commit `efa66fe5aa` | `Rock-v18.2.4-rotation` | New values use the v2 format | [18.2.4/manifest.json](18.2.4/manifest.json) |
| 18.3.5, commit `350116c4b1` | `Rock-v18.3.5-rotation` | Saves the Notification Message List filter | [18.3.5/manifest.json](18.3.5/manifest.json) |
| 18.10.1, commit `839251e854` | `Rock-v18.10.1-rotation` | Uses purpose-specific encryption, and encrypts settings at startup | [18.10.1/manifest.json](18.10.1/manifest.json) |

They were made and checked with the [v19 scripts](../v19/scripts), in the same way as the [v19 test databases](../v19/README.md). Keep a private copy of the site's `web.config` with each backup.

For 18.1.0 only, run the step `sideEffects` with `-HistoryAfter`. Its attribute history has the same format as Rock 17's, so the script needs the Id of the last history row from before the step `add`.
