# qst-reports

Cloudflare Worker behind Questionable's quest reports: players (opt-in) report whether a quest path worked, and Questionable shows how many runs of each path worked.

## What is stored

The latest result per character per quest path, plus report history:

- a salted hash of a hash of the character id (no names, no ids, no IP addresses),
- the quest id and a 16-character fingerprint of its path,
- worked or problem, and the plugin and path data versions; for a problem also the kind, sequence and step, and Questionable's last few actions.

Reports are deleted after 180 days, and once a path has been replaced: a newer path for the same quest has been around for 30 days and the old one got no reports in that time. The client's IP address is only used by the rate limiter.

Players who also opt in to zip uploads send Questionable's troubleshooting zip when a quest errors. The zip is kept in R2 under a 6-character code for 30 days; D1 keeps the code, the same salted character hash, quest, problem kind, Questionable version, size and time. From clients that put a `report.json` in the zip, D1 also keeps the sequence, step, path fingerprint, step type, territory, failed task and error text, and the error with its numbers and positions taken out (`error_group`), so zips that failed the same way can be listed together. Newer clients also send MappingTheRealm's version, its failure code and the zone the trip went to.

Of MappingTheRealm failures only 3 zips are kept per problem and zone the trip went to (`ZIPS_PER_PROBLEM`; `problem` is worked out from the error in `0006_mtr_details.sql`). Later ones keep their report and code (`stored = 0`) but not their file; downloading one gives a kept zip of the same problem, from the same quest if there is one. Deleting the last kept zip of a problem also deletes its other reports, so after a fix new zips are kept again.

Of errors from Artisan, AutoDuty, Feesh, Gather & Chill and Knightshopper no zip is kept at all, only the report and code (`stored = 0`). There is nothing to download for those.

History records keep their own IDs. Resolving an old report therefore cannot accidentally resolve a later report from the same character. Admin verification records the admin, time and viewed report cutoff for one exact path fingerprint; it does not add successful player reports.

## Set up

```sh
npm install
npx wrangler d1 create qst-reports           # copy the database_id into wrangler.jsonc
npx wrangler r2 bucket create qst-report-zips
npm run db:migrate:remote
npx wrangler secret put CHARACTER_SALT       # any long random string; never change it
npx wrangler secret put DISCORD_WEBHOOK_URL  # optional, see Discord below
npm run deploy
```

## Discord

With a `DISCORD_WEBHOOK_URL` secret, the Worker posts to that channel:

- each error zip that is kept: its code, quest, problem, QST version, step, territory, task and error, after the upload has answered;
- the paths that turned verified since the last status refresh (every 10 minutes), as one message with the quest names;
- a daily summary at midnight Central European time (summer time included), right after the daily clean-up: the last 24 hours' problem reports, worked reports and zips, the status page's counts, the quests with the most problems and errors seen in more than one zip. Days with no reports and no zips are skipped.

Make the webhook in the channel's settings (Integrations → Webhooks → New Webhook → Copy Webhook URL). Without the secret nothing is sent. A failed post is logged and never fails an upload or the clean-up. No character hashes are sent, and player text can't ping anyone.

## Admins

Each admin has their own token. Only its SHA-256 is stored.

Add an admin, or give one a new token (PowerShell; set `$name`, then send them the token from the clipboard):

```powershell
$name = 'aly'; $b = [byte[]]::new(32); [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); $t = -join ($b | % { $_.ToString('x2') }); $h = -join ([Security.Cryptography.SHA256]::Create().ComputeHash([Text.Encoding]::UTF8.GetBytes($t)) | % { $_.ToString('x2') }); npx wrangler d1 execute qst-reports --remote --command "INSERT INTO admins (name, token_hash) VALUES ('$name', '$h') ON CONFLICT(name) DO UPDATE SET token_hash = excluded.token_hash"; $t | Set-Clipboard; "Token for $name is on the clipboard"
```

A read-only token (reports and zips, no resolve or verify): run the same line, then

```sh
npx wrangler d1 execute qst-reports --remote --command "UPDATE admins SET role = 'viewer' WHERE name = 'knightmore'"
```

Remove an admin:

```sh
npx wrangler d1 execute qst-reports --remote --command "DELETE FROM admins WHERE name = 'aly'"
```

PowerShell for a random salt: `$b = [byte[]]::new(32); [Security.Cryptography.RandomNumberGenerator]::Create().GetBytes($b); -join ($b | % { $_.ToString('x2') })`.

## API

| Route | Who | |
| --- | --- | --- |
| `POST /v1/reports` | players | `{ character, quest, path, outcome: "worked" \| "problem", kind?, sequence?, step?, versions?, actions? }`. A Questionable version older than the current one is refused with 400 (see Old versions); builds up to 16.2.0.9 send no version with a worked report, so those still pass. 30 per minute per IP. |
| `GET /` | anyone | Status page: quests with issues, needing verification and verified, by the plugin's rules. Quest names come from XIVAPI in the viewer's browser. At the bottom, admins and viewers sign in with their token (kept for that browser tab only) to list uploaded zips (newest, by quest ID or report code) and download them. |
| `GET /v2/status` | anyone | `{ at, quests: { "<quest>": { "<path>": status } } }`; timestamps are Unix milliseconds. No character or admin identities. Worked out every 10 minutes and stored. `?fresh=1` with an admin `Authorization: Bearer` token works it out again (used after an admin action); without a valid token it gets the stored reply. 30 per minute per IP. |
| `GET /v2/quests` | anyone | `{ quests: ["<quest>"] }`: every quest in the live path bundle, from the `quests.json` that `publish-paths.yml` publishes with it. Empty when that can't be read; the status page then shows only quests with reports. |
| `GET /v2/admin/reports?quest=<quest>` | admins | `{ snapshot, reports }`, including historical problem reports, report IDs, resolution time/admin and whether each is the current meaningful report for that character/path. |
| `POST /v2/admin/resolve` | admins | `{ quest, id }`; resolves that report ID only, preserving history. |
| `POST /v2/admin/verify` | admins | `{ quest, path, snapshot }`; records verification and atomically resolves that path's problems through the viewed snapshot. Newer reports stay open. |
| `POST /v2/logs?character=&quest=&kind=&version=` | players | Body: the zip (must contain `report.txt`, at most 10 MB); `quest`, `kind` and `version` are optional; a `version` older than the current one is refused with 400 (see Old versions). Returns `{ code }`. 1 per minute per IP. |
| `GET /v2/admin/logs` | admins, viewers | `{ zips, next, total }` (total = every zip the filters match): newest 100; `?quest=<quest>`, `?kind=path\|mtr\|death\|step\|other\|none` (none = no problem sent, `notmtr` = everything but MappingTheRealm), `?from=<version>` for this QST version or newer (e.g. `16.0.0.4`), `?mtr=<version>` for this MappingTheRealm version or newer, `?group=<group>` for one error group, `?before=<next>` for the next page; `?code=<code>` for one zip. MappingTheRealm reports whose zip wasn't kept (`stored: 0`) are only listed with `quest`, `group` or `code`. Each zip also has `sequence`, `step`, `path`, `interaction`, `territory`, `task`, `error`, `error_group`, `mtr_version`, `failure_code` and `target_territory`, null for zips without a `report.json` or from older clients. |
| `GET /v2/admin/logs/groups` | admins, viewers | `{ groups }`: up to 500 error groups, most zips first, each `{ group, zips, quests, players, kinds, first, latest, example, quest, sequence, step }`; `players` counts distinct characters. MappingTheRealm's are grouped by problem and zone (e.g. `no route \| 153`), the rest by error text, quest and step (`quest`, `sequence` and `step` are null for MappingTheRealm's). Takes the same `quest`, `kind`, `from` and `mtr` filters. The status page shows them with "Group by error". |
| `GET /v2/admin/logs/<code>` | admins, viewers | The zip as a download. |
| `DELETE /v2/admin/logs/<code>` | admins | Deletes the zip and its row; 404 if it's already gone. |

Viewers can use the read-only admin routes; resolve and verify answer 403.

Problem kinds: `stuck`, `deaths`, `questBattle`, `missingPath`, `playerStopped`, `wrongTarget`, `other`.

The v2 status has `worked`, `total`, `recentWorked`, `recentProblems`, `lastReportAt`, `lastWorkedAt`, `fifthWorkedAt`, `lastProblemAt`, `lastProblemVersion` and `verifiedAt`. Missing timestamps are null. `lastProblemVersion` is the Questionable version sent with the newest unresolved problem, or null; the status page shows it for quests with issues. `repeatStopAt` is set when three or more players stopped by hand at the same sequence; the status page lists those quests apart from the ones with issues. Recent counts use an inclusive 30-day window. A manual stop is ignored before choosing each character's latest meaningful report, so it cannot erase earlier evidence. Resolved problems remain in the totals/history but are not unresolved problems and never become successful runs.

The client gives recent unresolved problems priority over verification, then uses five recent successful character reports or a verification within 30 days for green. Older or insufficient reports are orange; no evidence is grey. `fifthWorkedAt` and `lastProblemAt` let the client age those decisions accurately between refreshes.

Status aggregation reads each character/path's latest meaningful pointer, not the full 180-day event history. It still reads every report, so a cron runs it every 10 minutes and stores the result as `status.json` in the zip bucket; ordinary reads only return that file. When it is missing, the first read creates it. Fresh reads are not stored, so everyone else sees an admin's action after the next run.

## Old versions

Every 10 minutes the Worker reads Questionable's current live and testing versions from Puni.sh's plugin list (`https://puni.sh/api/plugins`) and stores them as `versions.json` in the zip bucket. Zips and reports from anything older are refused: a build on the live version's line (16.1.x) needs the live version, any other build the testing version. Changed builds that add digits to the last number (16.1.0.301 is 16.1.0.3) are refused too: anything from .100 up. When the list can't be read, the last stored versions stay.

## Upgrade an existing deployment

A migration can also be pasted into the dashboard's D1 console. Leave out the `--` comments, and finish with `INSERT INTO d1_migrations (name) VALUES ('<file name>');` so `wrangler d1 migrations apply` doesn't run it again.

For the cap on MappingTheRealm zips: apply `0005_zip_cap.sql`, then deploy. The old Worker keeps working in between, and zips already stored count towards the cap.

For error groups: apply `0004_zip_summary.sql`, then deploy. It only adds nullable columns, so the old Worker keeps working until the new one is deployed, and zips uploaded before stay without an error.

For zip uploads: create the R2 bucket (above), then apply `0003_report_zips.sql` and deploy. Older Workers ignore the new table and column.

Apply migration `0002_report_status.sql` before deploying the updated Worker, then deploy the matching plugin client. The migration backfills existing reports and adds triggers that also capture writes from the old Worker during rollout. The new client must treat a missing v2 endpoint as unavailable data, not an empty report set.

Use `npm run db:migrate:local` and the tests below for local verification. Remote migration and deployment are separate maintainer actions; neither is part of mirror validation.

## Develop

```sh
npm test           # vitest in the Workers runtime, local D1
npm run check      # regenerate worker-configuration.d.ts and type-check
```
