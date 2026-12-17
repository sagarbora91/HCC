# SF3 lane A2 `measlegacy`: DONE (all checks run 17 Dec 2026, evening)

Builder: Sonnet 5.5, 17 Dec 2026. Branch `claude/sf3-measlegacy` cut from `claude/sf3` (= `main` = `ae11e740`). The head commit is in the final report. The first pass (afternoon) skipped the heavy checks because ETP's tests held the PC; after the owner's go-ahead all of them were run through `tools\Invoke-Serialized.ps1`.

## NOT verified
- Hall events still differ from the workbook on nine FYs (0 against 81, 55, 71, 24, 5, 7, 5, 5, 2): a rough count by owner answer 6, not one of A2's moves.
- `dotnet test` of the other test projects and the full `Hcc.slnx` run were not run (the task named five projects; the gate does the rest). `Hcc.Legacy.Tests`, `Hcc.Billing.Tests` and `Hcc.Invoices.Tests` were run before the last small loader fix and not repeated after it.
- Phone layout (`[FIT]`) only as part of the stream group; no layout file changed.
- Only one server mutation check (below); the other three were done on the prototype.


## What changed (files)
Prototype (`03 Prototype/src/domain/analytics`): `types.ts` (optional `AnBill.legacyFy`, new `AnHall`, `AnRateChange`, optional `AnInput.halls`, `AnInput.rateChanges`), `legacy-input.ts` (passes them through), `legacy-core.ts` (`dueFy`, `hallsByFy`, `hallDue`), `legacy-revenue.ts` (halls columns in revenue-monthly FY summary and year-comparison summary), `legacy-zero.ts` (halls bad-debt line, bad debt by `legacy_fy`, rate-change events), `../reports/study-pack/management-pack.ts` (note text only).
Server (`08 Production/src/Hcc.Reporting/Analytics`): `LegacyCore.cs`, `LegacyRevenue.cs`, `LegacyZero.cs` (same rules, same column keys), `SqlAnalyticsInputSource.cs` (reads `lgc.bill.legacy_fy` and `lgc.stay.notes`, hall bills become `AnHall`, "Rate changed A -> B" notes become `AnRateChange`).
Tools: `tools/legacy/meas_golden_lgc.mjs`, `meas_golden_map.json` (two column regexes), `legacy_rules.py` (`parse_rate_changes`), `selftest_checks.py` (two checks).
Tests: `03 Prototype/tests/stream-sf3-measlegacy.mjs` (6), `08 Production/tests/Hcc.Meas.Tests/Analytics/Sf3MeasLegacyTests.cs` (4, never run), regenerated `08 Production/tests/Hcc.Reporting.Tests/MeasStudyA/fy26-parity.json` (written by `stream-meas-study-a`; new columns and the new empty `rate-change-events` section only).
Evidence: `sf3-measlegacy-golden-diff.md`, this file.
No migration was needed: `lgc.bill.legacy_fy` and `lgc.stay.notes` already exist (migration 4600). 4967-4969 unused. `extract.py` unchanged: it already writes "Rate changed A -> B" into the stay note; the note is parsed three times: `legacy_rules.parse_rate_changes` (used only by the extractor self-test), the golden harness (`meas_golden_lgc.mjs`, own regex and `Math.round(parseFloat*100)`) and the server (`SqlAnalyticsInputSource.cs`, own regex and `decimal * 100`, half away from zero). The three agree for notes with at most two decimals, which is what the legacy app writes (self-test 238 checks OK).

## The rule now in force
- **Halls (answers 1, 3):** hall bills (room CON / CONAC / CONF) never enter rooms bills, stays or rooms. They are loaded as `halls`. billed shows two lines: rooms (`Total billed`, unchanged) and halls (`Halls billed`), plus `Total billed incl. halls`. Bad debt shows rooms (`Due`) and halls (`Halls due`), plus `Total due incl. halls`. Unpaid legacy hall bills are bad debt (DEC-265).
- **Bad debt year (answer 2):** a legacy due is filed under the year on its bill number (`legacy_fy`); no `legacy_fy` (live rows, old loaders) = bill date as before. Applies to summary, bad-debt schedule and ageing by FY, rooms and halls alike, prototype and server.
- **Loader (answer 6):** every "Rate changed A -> B[, reason R]" in a legacy stay note is an event (A, B in paise per room per night), dated at check-out (arrival when none). When events are supplied (even none) a legacy stay is no longer judged by the stay-rate proxy; the `Zero rate` count is the number of "-> 0" events. New table `rate-change-events` (focus FY) lists A and B; `rate-changes-by-fy` gains events / set to zero / raised / lowered. Hall event counts stay a rough count (not changed).
- Where nothing is supplied (prototype without legacy source, FY26 fixture) every report is as before.

## Tests (counts)
- Start of lane: prototype streams of this area on the base: `stream-meas-study-a` 75/75, `stream-meas-study-b` 68/68, `stream-legacy-golden` 60/60, `stream-legacy-extract` 57/57. Full-suite start counts were not measured on the base; SF2B final gate on the same code: prototype 3585, server 4965. After my changes (final code): prototype `npm test` **3591/3591** in 4 processes (881 + 878 + 916 + 916), `npx tsc --noEmit` clean, `npm run build` OK.
- Server (final code): `dotnet build Hcc.slnx` **0 warnings, 0 errors**; `Hcc.Meas.Tests` **193/193** (incl. my 4 `Sf3MeasLegacyTests`); `Hcc.Reporting.Tests` **262/262** (incl. the parity test on the regenerated `fy26-parity.json`); earlier run: `Hcc.Legacy.Tests` 38/38, `Hcc.Billing.Tests` 128/128, `Hcc.Invoices.Tests` 63/63. Legacy extractor self-test OK 238 checks. Golden: see `sf3-measlegacy-golden-diff.md` (measured).
- Failures found and fixed on the way: (1) `Hcc.Reporting.Tests` catalogue cross-check (study columns): regenerated `catalogue.json` with `node tools/rpt-catalogue.mjs` (24d08eb8); (2) five report goldens drifted by exactly my new columns: accepted with `node tests/rpt-golden/accept.mjs` (d6b26200); (3) zero-rate was 5 short on three FYs because rate-change notes on hall stays were dropped: fixed in both loaders and the selector, 10 of 10 after (6246b362).
- Test files edited minimally: none of the existing tests. The golden map regex for `billed` and `badDebt` changed (named golden move, owner answers 1-3).

## Mutation checks (prototype, each reverted, nothing committed)
| Mutation | Result |
|---|---|
| `dueFy` ignores `legacyFy` (bill date decides) | `[SF3-A2] 2` and `2b` FAIL |
| halls not loaded into the halls line | `[SF3-A2] 1` FAIL |
| rate-change events ignored | `[SF3-A2] 3` FAIL |
| server: `DueFy` ignores `legacy_fy` | 2 of 4 `Sf3MeasLegacyTests` FAIL (bad debt by bill-number year, SQL loader); reverted, clean tree |

## Defaults used
- A hall bill = a legacy bill whose room list contains CON / CONAC (the loader's existing hall marker, DEC-199); hall FY for billed = bill date, for bad debt = `legacy_fy`.
- Halls billed = `net_paise` (total incl. GST), as the workbook's "Total billed"; hall GST = the four GST columns.
- Rate-change event date = check-out date, arrival when none (workbook rule). An event on a stay the rooms study leaves out (hall stay) still counts, as in the workbook; its room is the first room of the stay or empty.
- The cut-over table shows a "Legacy halls" row only when halls were loaded.
- On the 13 legacy bills that carry a hall and a guest room together, the whole bill, room part included, is in the halls line; it is not split and not counted twice (before the lane those 13 bills were left out of rooms too, so rooms do not move). DEC-199, legacy oddities kept.
- Hall event counts left as the rough count (owner answer 6).

## For the CA
Unpaid hall bills are shown as bad debt with a GST estimate included; whether they are written off with the rooms bad debt is the CA's call (DEC-265 unchanged).

## Open questions
None blocking. The golden shows billed, bad debt and zero-rate equal to the workbooks on all ten FYs; hall events stay the rough count.

## Shared files touched
None of the append-block files. Files outside the A2 row of contract section 3, accepted by the orchestrator (fix round, 18 Dec): `03 Prototype/src/domain/analytics/types.ts` (optional fields only), the five goldens `rpt.study.management-pack`, `receivables-bad-debt`, `revenue-monthly`, `year-comparison`, `zero-rate-complimentary` in `03 Prototype/tests/rpt-golden/goldens/` (new columns, one new empty section, titles, pack section count 12 to 13), `08 Production/tests/Hcc.Reporting.Tests/MeasStudyA/fy26-parity.json` (regenerated; input unchanged), the new `sf3-a2-parity.json` beside it, and the two generated `catalogue.json` copies. No migration, no `Hcc.slnx` line (new test file is inside an existing project). No file owned by another lane.

## Contract paragraphs corrected
`05 Delivery Evidence/Measurement/MEAS-DONE.md` section 5 gets a one-line pointer to this lane (billed, bad debt and zero-rate "owner decisions pending" are now answered in code); its measured table stays as the 7 Nov record. Contract section 7 A2 stays as written.

## Decisions proposed (reserved DEC-307 to 309)
- **DEC-307:** study billed shows rooms and halls as two lines plus a total including halls; unpaid hall bills are their own bad-debt line (MEAS answers 1, 3).
- **DEC-308:** legacy bad debt is filed under `legacy_fy`, the year on the bill number (MEAS answer 2).
- **DEC-309:** the zero-rate study counts "Rate changed A -> 0" note events with A and B in paise; the legacy stay-rate proxy is retired when events are loaded (MEAS answer 6).

## Hand-back checks
Line endings: `git diff --stat` equals `git diff --stat --ignore-cr-at-eol` on every commit. No run is going. Temp files: the scratch copy of the base code used for the golden before-run is removed (its `node_modules` junction was removed first, `fixwave-a` untouched). The `node_modules` junction of this worktree is in place. No legacy personal data in any committed file (synthetic rows, yearly totals only).
