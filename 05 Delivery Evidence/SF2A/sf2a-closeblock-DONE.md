# SF2A lane `closeblock` — DONE (owner answer QWQ-1, 2 Dec 2026)

Branch `claude/sf2a-closeblock` (base a5f35b70). Three Close-day blockers with an Owner / Manager override, both sides.

## What changed

**Rule.** Open POS checks, key cards not cancelled for departed rooms and backup not OK today block Close day. An Owner or Manager may close past exactly those three with a written reason (at least 10 characters after trimming, at most 300). The override never passes any other blocker. It is written to the audit log (`DAY_CLOSE_OVERRIDE` server / `DAY CLOSE OVERRIDE` prototype: who, when, which were open, reason), to the closing record (exceptions + `overrides` / `cls.close_override`) and shows as a line on the Owner digest of that business date (e-mail: `Day close overrides: N` + one line per override with name, time, what was open, reason; WhatsApp: count only). The measurement switch `meas.daily.blockClose` is untouched.

**Typed codes.** Prototype `ErrorCode`: `CLOSE_POS_OPEN`, `CLOSE_KEYS_OPEN`, `CLOSE_BACKUP_NOT_OK`. Server: HTTP 409 `INVALID_TRANSITION` with `details.reason` = the same name and `details.overridable` (true when every listed blocker can be overridden) — the pattern `MEAS_OFF` / `MODULE_OFF` already use; the wire enum `HccErrorCode` and the client `WIRE_CODES` were not widened (see Defaults).

Prototype (`03 Prototype`)
- `src/domain/streams/closing-signals.ts` (new): `naDepartedWithKeys`, `naBackupToday` (moved out of night-audit.ts; backup now has a demo equivalent via `sysHealthView`).
- `src/domain/streams/closing-override.ts` (new): `closingCanOverride`, `closingOverridable`, `closingHardBlockers`, `closingOverrideReason`, `closingOverrideDescribe`, codes.
- `src/domain/streams/closing.ts`: preflight gains `keys` and `backup`; `ClosingRecord.overrides`; `ClosingOverride` type.
- `src/services/mock/handlers/closing.ts`: `DAY_CLOSE { overrideReason }`.
- `src/domain/streams/night-audit.ts`: keys and backup lines `blocking:true`; `src/domain/streams/digest.ts`: override lines; `src/domain/errors.ts`; `src/services/mock/index.ts` (export).
- `src/clients/sync/closing.ts`: `DAY_CLOSE` sends `overrideReason` to `RunBusinessDayClose`.
- UI: `src/features/closing/CloseOverride.tsx` (new), `NightAuditPanel.tsx`, `DayClosing.tsx` (one sentence), `src/mobile/admin/Closing.tsx` (phone), CSS in `src/styles/v22-fixes.css` block `SF2A-CLOSEBLOCK` (tokens only, 48 px targets, wraps, full-width textarea).
- Tests: `tests/stream-close-override.mjs` + `tests/close-override-entry.tsx` (new, 13 tests), `tests/sync-closing.mjs` (+1).

Server (`08 Production`)
- `Hcc.Domain/Closing/CloseOverrideRules.cs` (new), `CloseRules.cs` (checks `keys`, `backup`; `Overridable`; `Blockers(..., overridden)`; typed reason in `Blocked`).
- `Hcc.Contracts/Closing/ClosingContracts.cs`: `RunBusinessDayCloseRequest.OverrideReason` (optional).
- `Hcc.Application/Closing/ClosingService.cs`, `ClosingPorts.cs`, `NightAuditLines.cs`: signal source (`ICloseSignalSource`), override flow (needs `PERM-CLS-005` + reason; preflight, final in-transaction check, audit, `cls.close_override`, record exception).
- `Hcc.Infrastructure.SqlServer`: `SqlNightAuditSignals` (rooms, last-run-failed), `SqlClosingStore.InsertCloseOverrideAsync`, `Reporting/SqlCloseOverrideDigest.cs`, `DigestDraftProjector`; `Hcc.Domain/Reporting/DigestBodies.cs`.
- `Hcc.Api/Endpoints/ClosingEndpoints.cs`, `NightAuditEndpoints.cs` (wiring).
- Migrations (registered with `tools/migrations-lock.mjs --add --accept-out-of-order`): **4942** `close_override_rbac_seed` (PERM-CLS-005 close.override: Owner, Manager), **4943** `close_override` (`cls.close_override`). 4944 unused.
- Tests: `tests/Hcc.Closing.Tests/Sql/CloseBlockerTests.cs` (new: 9 SQL + 5 pure tests).

Contract paragraph corrected: `02 Planning/agents/SF-CONTRACT.md` §13 row `qw-nightaudit` (owner answer QWQ-1, 2 Dec 2026).

## Tests run (all through the lock, label `sf2a-closeblock`)
- `npx tsc --noEmit`: clean.
- Prototype full suite, run in 4 chunks by file name (the single `npm test` dies silently after `stream-rpt-acc` on this PC, also in the other lanes' runs; `rpt-acc|rpt-built` together pass, 83/83): a `^stream-[a-f]` 1283 / 0 failed, b `^stream-[g-q]` 1240 / 0, c `^stream-r` 342 / 0, d `^stream-[s-z]|^sync-` 738 / 0. Each chunk includes the 68 base tests, so unique total = 3603 − 3 × 68 = **3399 passed, 0 failed**. `[FIT] no phone-layout file changed` passes (only `src/mobile/admin/Closing.tsx`, already on the allow-list, is touched; no allow-list change).
- `dotnet test tests/Hcc.Closing.Tests`: **107 passed, 0 failed**. `tests/Hcc.Access.Tests`: **113 / 0**. `tests/Hcc.Platform.Tests` (filter Migration + DatesAndErrors, incl. the migration-lock tests): **25 / 0**. `tests/Hcc.Integration.Tests` (filter: EndToEnd, F8Fix, F8IntSplitGolden, F8Tests2Split, F8dSplitMoney, F8dTestsB, F8eR8CompanyCredit, SfGolden, SystemHealth): **38 / 0**.
- Not the whole server solution (rule 6).

## Existing tests changed (and why)
Prototype
- `tests/stream-a2-till.mjs` [TILL] open POS check: error code `INVALID_TRANSITION` → `CLOSE_POS_OPEN` (own typed code, QWQ-1).
- `tests/stream-night-audit.mjs`: key-card line `blocking` false → true; backup line: a server answer without a backup is not OK and blocking (was a demo slice, blocking false), plus the demo's simulated nightly backup case; "nothing new blocks" test renamed and now expects `keys` / `backup` preflight ids.
Server
- `Hcc.Closing.Tests/NightAuditTests.cs`: keys / backup lines block (were "never block"); the "no blocker beyond the preflight" test lists `na.cash, na.keys, na.backup`; new case for a server without a signal source.
- `Hcc.Closing.Tests/Unit/DailyPackTests.cs`: preflight order and blocking flags include `keys`, `backup` (between `posVoids` and `shift`).
- `Hcc.Integration.Tests/F8dTestsBTests.cs`: blocking array all true; key line blocking true; backup details ("The last backup run failed; no good backup recorded" instead of "No backup recorded" when the only run failed; a failed latest run keeps the line not OK until a newer good run). `CloseDayAsync` now takes the server (signature change in `EndToEndTests.cs` and 8 callers: F8Fix, F8IntSplitGolden, F8Tests2Split, F8dSplitMoney, F8dTestsB, F8eR8CompanyCredit, SfGolden, EndToEnd) and first records a good Full backup run on the date: the day closes in them for a legitimate reason (the blocker is genuinely clear), not by weakening it.
- `Hcc.Closing.Tests/Harness/Hotel.cs`: seeds a good Full backup run on every business date 24 Oct–31 Dec 2026 (so every other close test has a genuinely clear backup); helpers `DeleteBackupsAsync`, `RecordBackupAsync`.
- `Hcc.Access.Tests/Sql/RbacV2MatrixTests.cs`: `LaterPermissions` pins PERM-CLS-005 (OWN, MGR).

## Defaults used
- **Backups not configured at all** (no run ever recorded: Trial install, demo server): the line says "No backup recorded", **blocks**, override available. Demo (prototype): the simulated nightly backup history counts (OK once the clock is past 02:00; "Run backup now" adds one); a server-mode client that cannot read System health (Manager) does not block locally and lets the server decide.
- **Backup not OK** = no good non-drill run, or the latest non-drill run failed, or the last good run finished before the business date (hotel local time). A good run on the business date **or later** counts (a close after midnight sees the 02:00 run of the next calendar day).
- **POS checks already blocked the close** before this lane (only pending POS void requests, `posVoids`, stay a hard blocker). POS open checks are now overridable and have their own code; pending void requests are NOT overridable (they are an existing blocker).
- An override sent when none of the three is open closes normally and records nothing.
- `null` / absent `overrideReason` = no override; an empty / short string = VALIDATION. Override permission on the server is a new grant PERM-CLS-005 (Owner, Manager), on top of PERM-CLS-002 (close); in the prototype it is the role (Owner, Manager).
- Typed code on the wire = `details.reason` on INVALID_TRANSITION (not new enum values), to avoid widening `HccErrorCode` / `WIRE_CODES` (the latter file is not UTF-8). The prototype client maps it to the plain INVALID_TRANSITION title; the server message already says what to do.
- Order of refusal without override: every older blocker first (so an old blocker is never hidden); POS stays where it was; key cards and backup after the cash shift in the prototype, and as checks after `posVoids` in the server preflight.

## Not verified
- No emulator, no phone-width browser run, no fit-check screenshot (not allowed); the 360 px / 48 px claims rest on render tests of the phone page and CSS assertions plus the existing FIT suites in the chunks above.
- Server-mode (APK / web against the server) override round trip: only the sync mapper is tested with a fake server; the real `RunBusinessDayClose` override is tested in the SQL tests, not through the client.
- A Manager in server mode does not see the backup state (System health is Owner / Tech admin): the override form is offered whenever the Owner / Manager is signed in on a production build, the server decides.
- The full single `npm test` was not obtained (see above); the full server solution was not run.

## Open questions / notes
- SCHEMA not bumped (new field `ClosingRecord.overrides` is optional). No APK version bump needed.
- Merge note: lane `invorder` also edits `F8dTestsBTests.cs`, `F8Tests2SplitTests.cs`, `SfGoldenTests.cs`, `F8IntSplitGoldenTests.cs`, `F8dSplitMoneyTests.cs`, `F8eR8CompanyCreditTests.cs` (all call sites of `CloseDayAsync`); expect a trivial textual conflict (`CloseDayAsync(s, staff.Owner, …)`).
- Old documents that say "show only" for the three lines: SF-CONTRACT §13 corrected; the F8 DONE files are history and unchanged.

## Shared files touched
`08 Production/Hcc.slnx` (block `SF2A-CLOSEBLOCK`), `08 Production/database/migrations.lock.json` (via the tool), `03 Prototype/src/styles/v22-fixes.css` (block `SF2A-CLOSEBLOCK`), `03 Prototype/src/services/mock/index.ts` (one export line), `02 Planning/agents/SF-CONTRACT.md` §13 row. No FIT allow-list change.

## Fix round 1 (Opus audit cc80c731, three items)
1. **Backup judged per database.** `SqlNightAuditSignals` now reads one row per `database_name` that has non-drill runs (Hcc, HccDocuments, ... no names hard-coded): the line is judged on the oldest of the databases' last good runs (null if any database has none), and a failed latest run of ANY database blocks. Tests `The_backup_is_judged_per_database...`: failed Hcc + good HccDocuments blocks; good Hcc + failed HccDocuments blocks; good Hcc + HccDocuments only from the day before blocks; both good closes. `Hotel.RecordBackupAsync` gained a database overload. The prototype models one backup history only (no per-database split), so its demo equivalent is unchanged.
2. **`cls.close_override`** (4943): FK `run_id` -> `cls.close_run`, trigger `TR_close_override_append_only` (UPDATE and DELETE refused); test `The_override_record_is_append_only_and_tied_to_its_run` (update, delete, unknown run id).
3. **Idempotent migrations.** 4942: `WHERE NOT EXISTS` on the permission and each grant. 4943: `OBJECT_ID` / `sys.indexes` guards, `CREATE OR ALTER TRIGGER`. Both hashes in `migrations.lock.json` refreshed (unreleased); `node tools/migrations-lock.mjs` is in step (241).

Tests (through the lock): Hcc.Closing.Tests **109 passed / 0 failed**; Hcc.Platform.Tests (Migration + DatesAndErrors, incl. migration-lock) **25 / 0**; Hcc.Integration.Tests (the day-closing classes) **38 / 0**. No prototype code changed in this round; the full `npm test` was not run. Not verified: the migrations were applied only through the test databases (fresh), not re-applied twice on one database; System health's own backup display (`SqlSystemHealthStore`) has the same per-database blind spot and was left alone (display only).
