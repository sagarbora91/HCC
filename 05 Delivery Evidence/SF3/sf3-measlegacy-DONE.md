# SF3 lane A2 `measlegacy`: DONE (code complete; heavy checks NOT run, PC busy)

Builder: Sonnet 5.5, 17 Dec 2026. Branch `claude/sf3-measlegacy` cut from `claude/sf3` (= `main` = `ae11e740`). The head commit is in the final report.

## NOT verified (PC busy)
ETP's ConformanceRunner processes (6 to 13 of them) ran for the whole 30 minutes the task allowed (17:50 to 18:24), so by rule none of these was started:
- the **legacy golden re-run** (`tools/meas-legacy-golden.ps1 -Extract`): `05 Delivery Evidence/SF3/sf3-measlegacy-golden-diff.md` therefore holds the expected differences and their rules, **not measured before / after paise**; the command to produce them is in that file;
- `dotnet build Hcc.slnx` (0 warnings / 0 errors): **the C# was never compiled**. A compile error is possible in `LegacyCore.cs`, `LegacyRevenue.cs`, `LegacyZero.cs`, `SqlAnalyticsInputSource.cs`, `Sf3MeasLegacyTests.cs`;
- `dotnet test` of `Hcc.Meas.Tests` (new `Analytics/Sf3MeasLegacyTests.cs`, 4 tests, never run), `Hcc.Reporting.Tests` (the parity test reads the regenerated `fy26-parity.json`), `Hcc.Legacy.Tests`, `Hcc.Billing.Tests`, `Hcc.Invoices.Tests`;
- the full prototype `npm test` (four processes) and `npm run build`; `[FIT]` was run only as part of the single-stream group below (no phone-layout file changed, no `FROM_MAIN` line added);
- C# mutation check (prototype mutation checks done, see below).

## What changed (files)
Prototype (`03 Prototype/src/domain/analytics`): `types.ts` (optional `AnBill.legacyFy`, new `AnHall`, `AnRateChange`, optional `AnInput.halls`, `AnInput.rateChanges`), `legacy-input.ts` (passes them through), `legacy-core.ts` (`dueFy`, `hallsByFy`, `hallDue`), `legacy-revenue.ts` (halls columns in revenue-monthly FY summary and year-comparison summary), `legacy-zero.ts` (halls bad-debt line, bad debt by `legacy_fy`, rate-change events), `../reports/study-pack/management-pack.ts` (note text only).
Server (`08 Production/src/Hcc.Reporting/Analytics`): `LegacyCore.cs`, `LegacyRevenue.cs`, `LegacyZero.cs` (same rules, same column keys), `SqlAnalyticsInputSource.cs` (reads `lgc.bill.legacy_fy` and `lgc.stay.notes`, hall bills become `AnHall`, "Rate changed A -> B" notes become `AnRateChange`).
Tools: `tools/legacy/meas_golden_lgc.mjs`, `meas_golden_map.json` (two column regexes), `legacy_rules.py` (`parse_rate_changes`), `selftest_checks.py` (two checks).
Tests: `03 Prototype/tests/stream-sf3-measlegacy.mjs` (6), `08 Production/tests/Hcc.Meas.Tests/Analytics/Sf3MeasLegacyTests.cs` (4, never run), regenerated `08 Production/tests/Hcc.Reporting.Tests/MeasStudyA/fy26-parity.json` (written by `stream-meas-study-a`; new columns and the new empty `rate-change-events` section only).
Evidence: `sf3-measlegacy-golden-diff.md`, this file.
No migration was needed: `lgc.bill.legacy_fy` and `lgc.stay.notes` already exist (migration 4600). 4967-4969 unused. `extract.py` unchanged: it already writes "Rate changed A -> B" into the stay note; `legacy_rules.parse_rate_changes` is the one place that turns it into paise (self-test 238 checks OK).

## The rule now in force
- **Halls (answers 1, 3):** hall bills (room CON / CONAC / CONF) never enter rooms bills, stays or rooms. They are loaded as `halls`. billed shows two lines: rooms (`Total billed`, unchanged) and halls (`Halls billed`), plus `Total billed incl. halls`. Bad debt shows rooms (`Due`) and halls (`Halls due`), plus `Total due incl. halls`. Unpaid legacy hall bills are bad debt (DEC-265).
- **Bad debt year (answer 2):** a legacy due is filed under the year on its bill number (`legacy_fy`); no `legacy_fy` (live rows, old loaders) = bill date as before. Applies to summary, bad-debt schedule and ageing by FY, rooms and halls alike, prototype and server.
- **Loader (answer 6):** every "Rate changed A -> B[, reason R]" in a legacy stay note is an event (A, B in paise per room per night), dated at check-out (arrival when none). When events are supplied (even none) a legacy stay is no longer judged by the stay-rate proxy; the `Zero rate` count is the number of "-> 0" events. New table `rate-change-events` (focus FY) lists A and B; `rate-changes-by-fy` gains events / set to zero / raised / lowered. Hall event counts stay a rough count (not changed).
- Where nothing is supplied (prototype without legacy source, FY26 fixture) every report is as before.

## Tests (counts)
- Start of lane: the prototype streams of this area on the base: `stream-meas-study-a` 75/75, `stream-meas-study-b` 68/68, `stream-legacy-golden` 60/60, `stream-legacy-extract` 57/57 (the base is `claude/sf3`; study-a measured after my first edit, one test then needed the cut-over row to be emitted only when halls exist, fixed, no test changed). Full-suite start count: **not measured** (PC busy). SF2B final gate on the same code: prototype 3585, server 4965.
- End: those four streams plus `stream-sf3-measlegacy` (6) and `stream-fit` together: **311/311** passed; `npx tsc --noEmit` clean; legacy extractor self-test OK 238 checks. Server: **not run**.
- Test files edited minimally: none of the existing tests. The golden map regex for `billed` and `badDebt` changed (named golden move, owner answers 1-3).

## Mutation checks (prototype, each reverted, nothing committed)
| Mutation | Result |
|---|---|
| `dueFy` ignores `legacyFy` (bill date decides) | `[SF3-A2] 2` and `2b` FAIL |
| halls not loaded into the halls line | `[SF3-A2] 1` FAIL |
| rate-change events ignored | `[SF3-A2] 3` FAIL |
Server twin mutation checks: not run (C# not compiled).

## Defaults used
- A hall bill = a legacy bill whose room list contains CON / CONAC (the loader's existing hall marker, DEC-199); hall FY for billed = bill date, for bad debt = `legacy_fy`.
- Halls billed = `net_paise` (total incl. GST), as the workbook's "Total billed"; hall GST = the four GST columns.
- Rate-change event date = check-out date, arrival when none (workbook rule); a "-> 0" edit on a stay with no guest room is skipped.
- The cut-over table shows a "Legacy halls" row only when halls were loaded.
- Hall event counts left as the rough count (owner answer 6).

## For the CA
Unpaid hall bills are shown as bad debt with a GST estimate included; whether they are written off with the rooms bad debt is the CA's call (DEC-265 unchanged).

## Open questions
None blocking. After the golden re-run, any FY difference not in the expected table of the golden-diff file is a bug to fix.

## Shared files touched
None of the append-block files. `fy26-parity.json` regenerated. No migration, no `Hcc.slnx` line (new test file is inside an existing project). No file owned by another lane.

## Contract paragraphs corrected
None. (Contract section 7 A2 and MEAS-DONE section 5 stay as written; MEAS-DONE's "owner decisions pending" for billed, bad debt and zero-rate are now answered in code.)

## Decisions proposed (reserved DEC-307 to 309)
- **DEC-307:** study billed shows rooms and halls as two lines plus a total including halls; unpaid hall bills are their own bad-debt line (MEAS answers 1, 3).
- **DEC-308:** legacy bad debt is filed under `legacy_fy`, the year on the bill number (MEAS answer 2).
- **DEC-309:** the zero-rate study counts "Rate changed A -> 0" note events with A and B in paise; the legacy stay-rate proxy is retired when events are loaded (MEAS answer 6).

## Hand-back checks
Line endings: `git diff --stat` equals `git diff --stat --ignore-cr-at-eol` (checked before the last code commit and again before this one). No run is going. Temp files: the scratch copy of the base code for the "before" run is deleted. The `node_modules` junction is in place; nothing else removed. No legacy personal data in any committed file (synthetic rows only).
