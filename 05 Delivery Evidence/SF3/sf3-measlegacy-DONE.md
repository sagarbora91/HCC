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

## Fix round (18 Dec 2026, after the Opus audit `sf3-measlegacy-AUDIT.md`)

| # | Finding | What was done |
|---|---|---|
| 1 | Zero-rate double count | One stay row and one expected charge per stay, same rule on both sides (`legacy-zero.ts`, `LegacyZero.cs`): a "-> 0" note on a stay that already has a stay-loop event, or an earlier note event, is marked a duplicate. Duplicates still count in `Zero by FY and category` (so the `Zero rate` column equals the workbook) but add no row to the stay-level tables (zero events, by month, by room, reasons, vs receipts, the events-by-FY chart) and no second expected charge to estimates A, B, C. The `Total` column of the category table stays the sum of its three columns, so a stay with a zero bill and a note shows 1 + 1 = 2 there. Tests: prototype `[SF3-A2] 3b` (zero bill + note: one row, A = C = Rs 4,000.00 not 8,000.00) and `3c` (two notes: count 2, expected once); C# `SF3_A2_one_stay_with_a_zero_bill...` and `..._two_to_zero_notes...`. Golden zero-rate re-measured: 10 of 10 equal the workbook, unchanged. |
| 2 | Receivables Summary by FY | Halls rows now sit after the rooms `Total`, then `Halls total` (subtotal) and `Total incl. halls`; the halls share is computed (share of the halls subtotal), not null; rooms rows and the rooms Total are unchanged. Nothing is added when no halls are loaded. One assertion block in prototype test 1 and C# test 1. |
| 3 | Parity coverage | Second synthetic case `08 Production/tests/Hcc.Reporting.Tests/MeasStudyA/sf3-a2-parity.json`, written by `stream-meas-study-a` (one hall bill, bill dated 3 Apr 2025 numbered 2024-25, four rate-change events of which three "-> 0": the finding-1 stay and a stay with two notes) and read by `StudyParityTests.The_SF3_A2_rules_give_the_same_tables_on_both_sides` (six selectors, every cell). `ReadInput` now reads `halls`, `rateChanges` and `legacyFy`. `fy26-parity.json` is unchanged (no diff). |
| 4 | golden-diff text | Literal tab removed; "Expected differences" table rewritten from the measurement (eight bills numbered 2025-26 dated in 2026-27, Rs 1,05,602.00, move from 2026-27 to 2025-26; 2024-25 does not move; the unpaid Rs 5,500.00 hall bill of 2025-26 named; halls billed per FY listed). |
| 5 | Rooms-only billed | `dryMetrics` entry `billedRooms` (`rpt.study.revenue-monthly`, `^FY summary`, `^Total billed$`). |
| 6 | Mixed bills | Said under Defaults: on the 13 mixed bills the room part is in the halls line (DEC-199). |
| 7 | Hall events | Left alone. |
| 8 | Files outside the A2 row | Listed and accepted under Shared files touched. |
| 9 | Prototype test 4 | Kept, not claimed as proof of contract test (4); the proof is the measured run. |
| 10 | Regex copies | Reworded (three copies); one-line pointer added to MEAS-DONE section 5. |

**Goldens:** no report golden moved in this round (`npm test` passes with the five accepted goldens unchanged): the fix changes only cases with a note on a stay that already has an event, or with halls in the receivables summary, and none of the golden fixtures has those. No existing rooms number moved.

**Runs at the head of the fix round (one at a time through `tools\Invoke-Serialized.ps1`):**

| Job | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm test` (4 processes) | 3594/3594 (3591 + 3 new: 3b, 3c, parity writer) |
| `dotnet build Hcc.slnx -maxcpucount:1` | 0 warnings, 0 errors |
| Hcc.Meas.Tests | 195/195 (193 + 2) |
| Hcc.Reporting.Tests | 263/263 (262 + 1 parity case) |
| Hcc.Legacy.Tests | 38/38 |
| Hcc.Billing.Tests | 128/128 |
| Hcc.Invoices.Tests | 63/63 |
| Legacy golden (extract mode) | room-nights, occupancy, ADR, repeat % ok on all ten FYs; billed and bad debt equal the workbook on all ten FYs, identical to the table above; zero-rate 10 of 10; only the nine hall-event lines mismatch (unchanged) |
| Mutation, prototype | duplicate rule off (`dup=false`): tests 3b and 3c FAIL (62/64), reverted |
| Mutation, server | duplicate rule off (`dup = false`): both new C# zero-rate tests FAIL (4 of 6 `Sf3MeasLegacy` pass), reverted |

`npm run build` was not re-run in the fix round (no UI file changed; last OK on bf157d21).

**Not verified:** the zero-rate stay-level tables on the real extract (superseded by Fix round 2: measured on the real extract, see below); `dotnet test` of the other projects and the full `Hcc.slnx` (the gate's job); `npm run build` in this round; hall events (rough count, owner answer 6).

## Fix round 2 (18 Dec 2026, after AUDIT2 findings 12 to 16)

| # | Finding | What was done |
|---|---|---|
| 12 | Kept row had expected Rs 0 | When a stay's own expected charge is 0 (the legacy stay carries the rate after the change), the kept row takes the first non-zero "from" rate of its "-> 0" notes x nights, in note order, and `short` (estimate B) is recomputed from it. Same rule in `legacy-zero.ts` and `LegacyZero.cs`. Tests with a stay rate of 0: prototype `[SF3-A2] 3d` and C# `SF3_A2_a_stay_with_its_own_rate_0_takes_the_first_non_zero_A_of_its_to_zero_notes` (A = B = C = Rs 4,000.00); the same case (stay S4, rate 0, zero bill, "2000 -> 0") is in `sf3-a2-parity.json`. |
| 13 | Entries vs stays labels | Category table column `Total` is now `Total entries`; the chart is "Zero-rate stays by FY"; the `Events` columns of Zero by month, Zero by room and Reasons ranking are now `Stays`; the method note has one added sentence (the category table counts entries, a zero bill plus a note counts in two columns, two notes count twice; every other table counts each stay once with one expected charge). Same texts on both sides. No number moved. Goldens accepted (three files, only these texts): `rpt.study.zero-rate-complimentary` (chart title in two places, method note), `rpt.study.management-pack` (chart title, method note), `rpt.study.receivables-bad-debt` (summary title, see 16). Catalogue files regenerated: no change. |
| 14 | Hall-only placeholder stay | `sf3-a2-parity.json` now carries a rate-change event for a stay id that is not in `stays` (`HS1`, room CONAC, "9000 -> 0"); it becomes a zero-events row with expected 1 night x Rs 9,000.00 on both sides, checked cell by cell by `StudyParityTests`. |
| 15 | DONE figures | See the real-extract table below. |
| 16 | Halls share label | The halls rows' share stays "share of the halls subtotal"; the Summary table title now says so ("...; halls rows: share of the halls subtotal"), both sides. The golden-diff line about the map now mentions `billedRooms`. |

**Real extract, stay-level tables (prototype selectors on `LG-EXTRACT\20261101-0531`, totals only, nothing from the extract committed), zero-rate report summed over the ten FYs:** 454 zero-event rows (614 before the fix round 1, so 160 duplicate rows in 74 stays are gone, as the auditor measured). Estimate A (expected charge of every zero-event stay) = Rs 14,03,621.39; the auditor measured Rs 16,67,442.99 before fix round 1 and Rs 13,93,983.39 after it (the Rs 0 rows). Estimate B = Rs 9,638.00 and estimate C = **Rs 9,638.00** (2017-18 Rs 2,400.00; 2019-20 Rs 4,185.00; 2025-26 Rs 1,339.00; 2026-27 Rs 1,714.00; zero in the other six FYs), which is the figure the auditor expected. Estimate A is Rs 2,63,821.60 lower than before fix round 1 (the duplicate stays' charge is counted once; the first non-zero A of a stay is used, so 11 stays keep a lower A than a later note, a gap of Rs 6,453.00, by design) and Rs 9,638.00 higher than after fix round 1 (the Rs 0 rows now carry their charge).

**Runs at the head of fix round 2 (one at a time through `tools\Invoke-Serialized.ps1`):**

| Job | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm test` (4 processes) | 3595/3595 (3594 + 1 new, 3d). A first run before the three golden texts were accepted failed only the `[F7-R1 RPT]` golden drift check (3594/3595), as expected |
| `dotnet build Hcc.slnx -maxcpucount:1` | 0 warnings, 0 errors |
| Hcc.Meas.Tests | 196/196 (195 + 1) |
| Hcc.Reporting.Tests | 263/263 (parity case grown to six events) |
| Legacy golden (extract mode) | 71 lines ok; billed, bad debt and zero-rate ok on all ten FYs (zero-rate 10 of 10); only the nine hall-event lines mismatch, unchanged; before / after table unchanged |
| Mutation, prototype | rule 12 off: `[SF3-A2] 3d` and the parity writer (S4 expected) FAIL, reverted |
| Mutation, server | rule 12 off: the new C# test FAILS (6 of 7 pass), reverted |

Hcc.Legacy, Hcc.Billing and Hcc.Invoices were not re-run (no loader touched in this round; they last passed in fix round 1: 38, 128, 63).

**Not verified:** the stay-level tables through `SqlAnalyticsInputSource` on SQL (no `lgc` data on this PC; the real-extract run uses the harness loader, which follows the server loader's rules); `npm run build` (no UI file changed); the other `dotnet test` projects and the full `Hcc.slnx` (the gate); hall events (rough count).

## Fix round 3 (18 Dec 2026, after AUDIT3 finding 17; notes 18 and 19)

**17. Estimate B for note rows.** A row that comes from a "-> 0" note now carries a shortfall when its stay has a bill: expected charge minus the stay's billed room charge, never below 0 (same rule on `legacy-zero.ts` and `LegacyZero.cs`; the kept row's shortfall was already recomputed in fix round 2). Tests: prototype `[SF3-A2] 3e` and C# `SF3_A2_a_note_row_whose_stay_has_a_bill_has_a_shortfall_in_estimate_B` (expected Rs 4,000.00 x 2 stays, billed Rs 1,000.00 and Rs 9,000.00: A = Rs 8,000.00, B = Rs 3,000.00 with the floor at 0, C = 0). Stay S5 (rate Rs 2,000.00, 2 nights, billed room charge Rs 1,000.00, note "2000 -> 0") added to `sf3-a2-parity.json`, so both twins are compared cell by cell on it.

**Real extract (prototype selectors, totals only, ten FYs):** estimate B = **Rs 1,36,933.81** (fix round 2: Rs 9,638.00; the auditor expected about Rs 1,36,934). Estimate A Rs 14,03,621.39, estimate C Rs 9,638.00, 454 zero-event rows and the `Zero rate` count (10 of 10 against the workbooks) did not move.

**Mutation checks:** shortfall of note rows forced to 0: prototype `3e` FAILS (85 of 86 pass); server test FAILS (7 of 8 pass); both reverted.

**Notes left as they are, as asked:** 18 the server builds its `kept` map with `ToDictionary` (throws on a duplicate stay id) while the prototype's `Map` keeps the last one; stay ids are unique by construction (26,981 of 26,981 on the extract), so it cannot happen today. 19 the parity case compares section keys, column keys, row kinds and cell values, not labels or titles (the goldens pin the prototype's texts; nothing pins the server's); this is how the parity test was designed.

**Runs at the head (one at a time through `tools\Invoke-Serialized.ps1`):**

| Job | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm test` (4 processes) | 3596/3596 (3595 + 1 new, 3e); no golden moved, none accepted |
| `dotnet build Hcc.slnx -maxcpucount:1` | 0 warnings, 0 errors |
| Hcc.Meas.Tests | 197/197 (196 + 1) |
| Hcc.Reporting.Tests | 263/263 (parity case grown by S5) |
| Legacy golden (extract mode) | 71 lines ok; zero-rate 10 of 10, billed and bad debt unchanged; only the nine hall-event lines mismatch |

One slip on the way: the first commit of this round put a comment in front of `evs.push(ev);` in `legacy-zero.ts` and swallowed it (five prototype tests failed). It was caught by the quick stream run, my half-started check chain was stopped, the line was restored in the next commit, and every figure above is from the run after that.

**Not verified:** the zero-rate tables through `SqlAnalyticsInputSource` on SQL (no `lgc` data on this PC); `npm run build` (no UI file changed); Hcc.Legacy / Billing / Invoices (no loader touched; last green in fix round 1); the other projects and the full `Hcc.slnx` (the gate).
