# SF3 lane A3 `smallfix` — DONE

Branch `claude/sf3-smallfix` (cut from `claude/sf3` = `ae11e740`), worktree `E:\Projects\HCC\worktrees\sf3-smallfix`. Sonnet builder; no Opus audit for this lane (contract section 8). Head commit: see the final report (the commit that holds this file).

## What changed

**1. Customers merge screen (prototype, desktop + phone)**
- D26-1 `domain/streams/customer-merge.ts` `cmxRows`: Lifetime spend uses `money()` (whole rupees, or two decimals), no longer `toLocaleString` (which showed `12,345.5`).
- D26-2 `styles/v22-fixes.css` block `SF3-SMALLFIX`: a rule between the two customer columns in every theme and a full `--line-strong` grid in high contrast (token colours only, no hex, no new token, `themes.css` untouched).
- D26-3 `cmxKeepLabels()`; `Merge.tsx` and `MergeMobile.tsx` use it: "Merge into <name>"; when both customers have the same name (that is what makes them duplicates) the label adds what tells them apart (mobile, else e-mail, else the number of stays); never two equal labels. The command is unchanged.

**2. "Not the same person" on the server (migration 4970)**
- `database/migrations/4970_crm_merge_dismissal.sql`: table `crm.merge_dismissal` (pair stored ordered, who/when, reversal columns, rows never deleted, one live row per pair). Registered in `migrations.lock.json` and `Hcc.slnx` (block `SF3-SMALLFIX`).
- Commands `DismissCustomerMergePair {keyA,keyB}` (PERM-CRM-003 = Owner and Manager, same as the merge; idempotent in either order; audit `CRM_MERGE_DISMISS`) and `ReverseCustomerMergeDismissal {dismissalId}` (Owner: existing PERM-MST-002, constant `CustomerPermissions.Owner`, no new permission; idempotent; audit `CRM_MERGE_DISMISS_REVERSE`). Every command audits, a repeat audits "no change" (the runner insists).
- `GET /customers/duplicates` leaves dismissed pairs out and returns the live dismissals in an optional `Dismissed` list (no new GET route, so no role-read fixture change). A deliberate merge of a dismissed pair is still possible (dismissal hides a suggestion, it is not a ban).
- Prototype: handler `CUSTMERGE_DISMISS` is idempotent (was INVALID_TRANSITION), new `CUSTMERGE_UNDISMISS` (Owner only); sync client maps both to the server commands (the "unmapped" note is gone); the screens always offer "Not the same person" (it was hidden in production) and the Owner sees "Marked as different people (n)" with "Propose again".

**3. System health backup check per database**
- `SystemHealthService.cs`: `BackupHealthRules` (a database is OK when it has a successful backup and its latest run did not fail; one database not OK makes the whole check not OK; a listed database with no run is "No backup recorded"; words = the close blocker's `CloseOverrideRules.BackupState`). `SqlSystemHealthStore.BackupsAsync` reads one row per database (`BackupSummary.PerDatabase`).
- Contract `SystemHealthView` gains optional `BackupOk` and `BackupDatabases` (`DatabaseBackupView`); older clients ignore them; `LastBackup` / `LastSuccessfulBackupUtc` unchanged. The close check (`SqlNightAuditSignals`) already judged per database since 4671 and is unchanged.

**4. Close day reads `meas.daily.blockClose`**
- Server: new check `meas` in `CloseRules` (listed only while it has items, so the list of checks is unchanged with the switch off), in `PreflightBlocking`, NOT in `Overridable`; typed `CLOSE_MEAS_EXCEPTIONS` (INVALID_TRANSITION + `details.reason`, `overridable:false`). Port `ICloseMeasurementSource` (ClosingPorts.cs); `ClosingService` asks it in the preflight step and in `GetPreflightAsync` (not inside the close barrier transaction: it reads through the reports' own connections). Implementation `Hcc.Reporting/Reports/MeasDaily/CloseMeasurementSource.cs` (new file): switch off or not boolean = empty and the reports are not run; ON = runs the eight daily-control reports for the business date and lists those with a non-empty `exception` cell, in the prototype's words; a switched-off measurement item is skipped; a report that throws never blocks. Registered in `HccComposition.cs` (one line, `SF3-SMALLFIX`) and in `ClosingEndpoints.cs`.
- Prototype: `DAY_CLOSE` refuses with `CLOSE_MEAS_EXCEPTIONS` when `measBlockClose(s).blocked` (existing pure function, now called); the preflight lists a `meas` item through a hook (`closingHooks.measReasons`, set by the close handler: importing the report functions into `closing.ts` made an import cycle that broke `stream-meas-rpt-daily`).

**5. Paper forms (outside the repo)** — see "Paper forms" below.

## The rule in force (plain words)
- Two customers with the same name no longer get two identical buttons; lifetime spend never shows one decimal; the Notes cells are separated in high contrast.
- "Not the same person" (Owner or Manager) hides a pair for good, on the demo and on the server; the Owner can bring it back.
- System health says "backup not OK" as soon as any one database has no good backup or its last run failed.
- When the Owner switches "Day close waits for open measurement exceptions" ON, Close day is refused while any of the eight daily-control reports has a red row for the business date. Nobody can override it (the override passes only POS checks, key cards and backup). OFF (default) changes nothing.

## Tests (counts measured on this branch)
| Suite | Before (base `claude/sf3`) | After | New |
|---|---|---|---|
| `Hcc.Customers.Tests` | 132 | 136 pass, 0 fail | 4 (`Sf3NotSamePersonTests`) |
| `Hcc.Closing.Tests` | 109 | 116 pass, 0 fail | 7 (`Sf3MeasBlockCloseTests` 5, `Sf3SystemHealthBackupTests` 2) |
| `Hcc.Platform.Tests` | not measured | only the new file run: 4 pass | 4 (`Sf3BackupPerDatabaseTests`) |
| prototype `npm test` | 3585 (SF2B gate) | 3592/3592 pass (4 processes; the first full run had 11 failures, all the RBAC command table lacking `CUSTMERGE_UNDISMISS`, fixed in `tests/stream-rbac-matrix.mjs`, then re-run in full) | 7 (`stream-sf3-smallfix.mjs`) |
`npx tsc --noEmit` clean. `dotnet build Hcc.slnx`: 0 warnings, 0 errors.
Contract section 7 "A3" points: (1) D26-1, (2) D26-2, (3) D26-3, (4) Not the same person, (5) System health per database, (6) Close day switch both sides: all covered; (7) paper forms: checked by a scratch script (below).

Changed existing tests (minimal): `tests/stream-fx-merge-ui.mjs` — dismissing a pair twice is now idempotent (was INVALID_TRANSITION) and "Not the same person" is now a server command (was asserted unmapped; one POST route added to the fake server). Owner answer behind both: decision D-6 default (contract section 9).

Mutation checks (disable the rule, test fails, restore; nothing committed): close assert removed → 2 prototype tests fail; labels made equal → 1 fails; D26-1 back to `toLocaleString` → 1 fails; dismiss not stored → 1 fails. Server mutation checks were NOT run (a full rebuild each; the server tests exercise the rules end to end on SQL).

## Paper forms (documents outside the repo, not committed)
Generator `E:\Projects\HCC\Manual System\tools\build_stationery.py` (`HOTEL["checkout"]` `12:00 noon` → `11:00 am`) and `tools\build_plan_docx.js` (the "Check-out time" row) changed; check-in 12:00 noon stays. Backup of everything overwritten: `E:\Projects\HCC\Manual System\_before-sf3-smallfix\` (Stationery, both generators, the plan .docx).
Changed files (text differs from the backup; the other 49 PDFs print no check-out time and were regenerated with the same text):
- `E:\Projects\HCC\Manual System\Stationery\FO-01 Guest Registration Card.pdf`
- `E:\Projects\HCC\Manual System\Stationery\FO-04 Reservation Confirmation Slip.pdf`
- `E:\Projects\HCC\Manual System\Stationery\FO-08 Tax Invoice (Manual Bill Book).pdf`
- `E:\Projects\HCC\Manual System\Stationery\00 Hotel Parth - Manual Stationery Pack (all forms).pdf`
- `E:\Projects\HCC\Manual System\Hotel Parth - Manual Operations Plan.docx`
- `E:\Projects\HCC\Manual System\tools\build_stationery.py`, `tools\build_plan_docx.js`
All 51 PDFs and the index CSV were rewritten by the generator (timestamps differ). Verification (scratch script, not committed): text extracted from all regenerated PDFs: no "Check-out 12:00" anywhere; "Check-out 11:00 am" in FO-01, FO-04, FO-08 and the pack; the only remaining "12:00" is "Check-in 12:00 noon"; the plan document has "Check-out time 11:00 am" and no 12:00.
**Not changed (not forms, listed for the orchestrator):** the training material under `E:\Projects\HCC\Manual System\Training\` still says check-out 12:00 noon (`tools\story.py`, `modules.py`, `role_cards.py`, the M1 notes, TRAINING_NOTES.md item 8, decks / videos built from them). Needs its own pass with the media rebuild.

## Defaults used
- **Reading of the "block the close" switch (the contract writer could not find it):** the Master configuration key `meas.daily.blockClose` is labelled "Day close waits for open measurement exceptions" (`MeasurementCatalogue.cs`, `measure.ts`); MEAS-CONTRACT 1.4 calls it "the only way a measurement can block a close"; the prototype already had the pure function `measBlockClose` (never called) that lists every night-audit measurement line that is not ok = the eight daily-control reports (flash, rate variance, room discrepancy, high balance, allowances and voids, no-show and cancellation, inventory, cashier variance; NOT regrets) with at least one red row for the business date. The owner answers file does not say more. I took exactly that (not narrower, not wider).
- Not overridable by the Owner / Manager override (DEC-295 passes only POS, keys, backup; the Owner can switch the setting off instead). Evaluated at the preflight step (before the room nights are posted) and in the preflight view; not re-checked inside the close barrier transaction (the reports use their own connections), so an exception that appears only after the nights are posted does not block that close.
- A report that cannot be read never blocks; a switched-off report is skipped (MEAS-CONTRACT 1.4).
- Reversal of "Not the same person" is Owner only (`PERM-MST-002`); dismissal itself uses the merge permission.
- Check-out label "11:00 am" (the old text was "12:00 noon").
- System health: a database the panel lists with no backup run at all counts as not OK; the main database's runs are recorded as `Hcc` whatever its server name.

## For the CA
Nothing.

## Open questions / not done
- Production "Customers list still shows a merged-away customer" (HANDOFF Session 19): listed, not fixed (the brief says so).
- Prototype System health screen does not show the per-database backup lines yet (the server contract carries them; the screen file is not in this lane's list).
- Training media still say 12:00 (above).

## NOT verified
- `[FIT]` and the other prototype suites: verified by the full run above. Server: the full `Hcc.Customers.Tests` / `Hcc.Closing.Tests` ran; see below for what did not.
- Not run: `Hcc.Billing.Tests`, `Hcc.Invoices.Tests` (this lane touches no billing file), `GstSpecifiedPremisesPerfTests` (no tariff lookup touched), the whole `Hcc.Platform.Tests` project (only the new file), the full `Hcc.Customers.Tests` was run before the last audit-text change (the new file and the two neighbouring suites were re-run after it: 26 pass).
- The `meas` check was exercised on SQL with a fake exception source; the real eight reports were run only as fakes in the unit tests (no SQL data producing a red row was built).
- No emulator, no phone screen check of the new "Marked as different people" list (stage D).
- Heavy jobs: ETP tests were running on this PC during much of the session. After the first wait I started the `dotnet build`, the Customers / Closing / Platform test runs and two full `npm test` runs (about 19:28 and 19:46) although my own check still showed 1-2 foreign `testhost` / `vstest` processes; I counted them but did not stop for them. Corrected after the orchestrator's message of 19:5x: no further heavy job is started by this lane. Nothing owed is left; the lane has no "NOT verified (PC busy)" items beyond those listed above.

## Shared files touched
`08 Production/Hcc.slnx` and `database/migrations.lock.json` (4970, block `SF3-SMALLFIX`), `Hcc.Api/HccComposition.cs` (one line), `Hcc.Api/Endpoints/ClosingEndpoints.cs` and `CustomersEndpoints.cs`, `03 Prototype/src/styles/v22-fixes.css` (block), `src/domain/errors.ts` (one code). Not in the lane's list but needed: new file `Hcc.Reporting/Reports/MeasDaily/CloseMeasurementSource.cs`, `Hcc.Domain/Closing/CloseRules.cs`, `Hcc.Contracts/Customers/CustomerContracts.cs`, `Hcc.Infrastructure.SqlServer/Customers/SqlCustomerStore.cs`, `Hcc.Infrastructure.SqlServer/Health/SqlSystemHealthStore.cs`, `Hcc.Application/Customers/CustomerQueries.cs`. No file of lanes A1 / A2 was edited. FIT: `MergeMobile.tsx` is already in `FROM_MAIN`; no new line needed; `[FIT]` test passes in the full run.
Line endings: `git diff --stat` and `--ignore-cr-at-eol` give the same numbers.

## Contract paragraphs corrected
SF3-CONTRACT section 0/9 call "Not the same person" demo-only context; nothing wrong to correct. SF-CONTRACT 209 (qw-nightaudit) says the measurement switch "is separate and unchanged": it is now read by Close day (this lane). The orchestrator should add that sentence when it updates the contract text (contracts are not edited by this lane beyond the DONE file).

## Decisions proposed (DEC-310–311)
- **DEC-310:** "Not the same person" is a stored, reversible decision on the server: a dismissed pair is never proposed again, Owner or Manager dismisses (PERM-CRM-003), only the Owner reverses; a deliberate merge of the pair stays possible (D-6 default).
- **DEC-311:** The Owner's switch `meas.daily.blockClose` makes open exceptions of the eight daily-control reports block Close day; it is not overridable; System health judges backups per database. Owner confirms.
