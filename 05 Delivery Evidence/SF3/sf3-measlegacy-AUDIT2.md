# SF3 lane A2 `measlegacy`: AUDIT2 (re-check after the fix round; Opus, audit only)

Auditor: Opus 5.5, 18 Dec 2026. Branch `claude/sf3-measlegacy`, fix round `880218ab..0abd3559` (5 commits, 11 files, +189 / -41), read against the first audit `sf3-measlegacy-AUDIT.md`. The audit changed no code and no test. Scratch scripts and outputs were kept outside the repository and deleted; nothing from the legacy extract was written into the repository.

## Verdict: **FIX**

Findings 2 to 10 are closed. Finding 1 is closed in form: the rule is the same on both twins, the tests exist on both sides, and the real extract no longer has a duplicate stay row. In substance it is **not closed**. On the real extract the de-duplication keeps the stay-level row whose expected charge is **Rs 0**. Legacy stays store the rate after the change, so the rate on such a row is 0. As a result, estimate C (stays whose bill is zero) drops from Rs 13,159 to **Rs 0 in every year**, and estimate A loses the same stays' charge (finding 12, must-fix). The `Total` column of "Zero by FY and category" is correct arithmetic but misleading as labelled (finding 13, should-fix). Both are small fixes by the same builder, one change on each twin plus one test each. After that, an AUDIT3 re-check of those two points only is enough.

## How I checked

- Read the full fix diff (`git diff 880218ab..0abd3559`) and the surrounding code of `legacy-zero.ts`, `LegacyZero.cs`, `StudyParityTests.cs`, `stream-meas-study-a.mjs`, `stream-sf3-measlegacy.mjs`, `Sf3MeasLegacyTests.cs`, the golden map and the evidence files.
- `npx tsc --noEmit`: clean. `node tests/_one.mjs tests/stream-sf3-measlegacy.mjs tests/stream-meas-study-a.mjs`: 28 passed, 0 failed. After the run `git status` was clean, so the committed `fy26-parity.json` and `sf3-a2-parity.json` are byte for byte what the prototype writes today.
- **Mutation check of the new parity case (scratch only).** I built nine prototype bundles in scratch, each with one rule changed in memory through an esbuild load hook, with no file in the repository touched. Each bundle ran the six selectors on the committed `sf3-a2-parity.json` input and compared the result with its `expected`. A change detected here is one the server side's `The_SF3_A2_rules_give_the_same_tables_on_both_sides` would then fail on.

  | Change on one side | Result |
  |---|---|
  | none (baseline) | equal: the committed file matches |
  | de-duplication off (`sv=evs`) | detected: zero-rate-complimentary |
  | `seen` not seeded with the stay-loop events | detected: zero-rate-complimentary |
  | `dueFy` ignores `legacyFy` | detected: receivables-bad-debt |
  | halls left out of `hallsByFy` | detected: revenue-monthly, year-comparison |
  | rate-change events ignored | detected: zero-rate-complimentary |
  | halls share back to null | detected: receivables-bad-debt |
  | `Halls total` row removed | detected: receivables-bad-debt |
  | placeholder stay (hall stay) given 2 nights instead of 1 | **not detected** (see finding 14) |

- **Real extract, before / after the fix round (totals only, scratch only).** I ran a scratch copy of `tools/legacy/meas_golden_lgc.mjs` on `LG-EXTRACT\20261101-0531`, all ten FYs, once at `0abd3559` and once with `legacy-zero.ts` swapped in memory for its `880218ab` text. That copy builds its input with the server loader's rules, and the selectors are the parity-tested twins. Both runs gave 26,981 stays, 25,381 bills, 32,054 receipts, 34 rooms and 21 reports, none failed. Only two reports changed between the runs: receivables-bad-debt (`summary` only) and zero-rate-complimentary (the stay-level tables `zero-events`, `zero-by-month`, `zero-by-room`, `reasons-ranking`, `zero-vs-receipts`, `revenue-given-up` and the `events-by-fy` chart). Every other report, every rooms table and `zero-by-fy-category` are identical.

## Findings 1 to 10 of the first audit

| # | Status | Evidence |
|---|---|---|
| 1 Zero-rate double count | **Closed in form, not in substance** | Same rule on both twins: prototype `seen.has` then `add`, server `!seen.Add`, `seen` seeded from the stay-loop events, `sv = evs` without duplicates for every stay-level table and estimates A, B, C, while `byCat` still counts every event. Tests on each side: prototype 3b and 3c, C# `..._zero_bill_and_a_to_zero_note...` and `..._two_to_zero_notes...`. On the real extract, before the fix: 614 stay rows, 160 of them extra, in 74 stays over 9 FYs. After the fix: 454 rows, 0 duplicates. The `Zero rate` count is unchanged (95, 104, 67, 35, 51, 66, 28, 73, 58, 31 = the workbook). **But** see finding 12. |
| 2 Receivables summary Total | Closed | Both twins: the rooms rows and rooms `Total` are unchanged, then the halls rows, `Halls total` (subtotal) and `Total incl. halls`. Real extract: rooms Total Rs 16,59,272 in 366 bills; halls Rs 54,009 / 5,550 / 5,500 (shares 83 / 8.5 / 8.5); Halls total Rs 65,059 in 8 bills; Total incl. halls Rs 17,24,331 in 374 bills, equal to the Bad Debt Schedule's `Total due incl. halls`. No halls rows appear when no halls are loaded (tested both sides). The viewer keeps the trailing subtotal and total under every page (`splitTail`); the rooms `Total` sits in the body, which is harmless at 14 rows. |
| 3 No parity case on the new rules | Closed (gap in finding 14) | `sf3-a2-parity.json` is written by `stream-meas-study-a` and read by `StudyParityTests` (six selectors, every section key, column, row kind and cell). `ReadInput` reads `halls`, `rateChanges` and `legacyFy`; the test asserts that the case really carries them. The `.csproj` glob `MeasStudyA\*.json` copies the new file. Seven of eight one-side changes are detected (table above). |
| 4 golden-diff text | Closed | No tab left (0 tab characters). The table is rewritten from the measurement and agrees with my own recompute: 2024-25 does not move, eight bills (Rs 1,05,602) move from 2026-27 to 2025-26, the Rs 5,500 hall due of 2025-26 is named, and halls billed per FY are 617,894 / 372,859 / 487,404 / 173,823 / 24,707 / 70,380 / 70,972 / 74,254 / 18,299 / 0. One stale line remains: "Nothing else in the map changed", although `dryMetrics` gained `billedRooms` in this round (note). |
| 5 Rooms-only billed in the golden | Closed | `dryMetrics` gained `billedRooms` (`rpt.study.revenue-monthly`, `^FY summary`, `^Total billed$`). The FY summary column label is exactly `Total billed`, and `$` keeps it from matching `Total billed incl. halls`. Read by `meas_golden.py` in dry mode. |
| 6 Mixed bills wording | Closed | The DONE file says the 13 mixed bills are in the halls line, room part included, not split and not counted twice (DEC-199). |
| 7 Hall events | Closed (nothing asked) | Left alone, as recommended. |
| 8 Files outside the A2 row | Closed | Listed in the DONE file and accepted by the orchestrator. |
| 9 Test quality | Closed | New tests for findings 1 and 2 on both sides; prototype test 4 is no longer claimed as proof. |
| 10 DONE claims | Closed | The "one place" line is reworded to three parsers, and the MEAS-DONE section 5 pointer is added (one line, dated 18 Dec). |

The orchestrator's question on the `Total` column is answered in finding 13.

## New findings

12. **Must-fix: the de-duplication keeps a Rs 0 expected charge for every stay that has a zero bill and a "-> 0" note.** `03 Prototype/src/domain/analytics/legacy-zero.ts` lines 17-31 and `08 Production/src/Hcc.Reporting/Analytics/LegacyZero.cs` lines 19-39.
    - **What happens.** The stay-loop row comes first and is kept. Its expected charge is `s.ratePaise × nights`. A legacy stay carries the rate after the change, which is 0 once the note says "-> 0". The note row, which carries the real rate A (`fromPaise × nights`), is the one marked as a duplicate and dropped.
    - **Real extract.** All 6 such stays keep a row with expected Rs 0. Estimate C was Rs 13,159 before the fix round (2017-18 Rs 2,400; 2019-20 Rs 6,367; 2025-26 Rs 2,678; 2026-27 Rs 1,714) and is **Rs 0 in all ten FYs** after it. Estimate A loses the same stays' charge. The stay-level `Expected room charge` columns (zero events, zero by month) show Rs 0 for them.
    - **Synthetic check (scratch).** Stay rate 0, 2 nights, bill room charge 0, one note "2000 -> 0": 1 row, expected 0, A = B = C = 0. The right answer is Rs 4,000 for A and C.
    - **Why the tests pass.** 3b and both C# tests use a stay rate of Rs 2,000 equal to the note's A, so they cannot tell the two charges apart.
    - **Right.** Keep one row per stay, but give the kept row the stay-loop charge when it is above 0, and otherwise the first non-zero "from" rate of that stay's "-> 0" notes × nights, in note order. Recompute `short` from it as well. Use the same rule on both twins, and add one test each side with a stay rate of 0 (zero bill plus a "2000 -> 0" note gives A = C = Rs 4,000).
    - **Expected real result.** C becomes Rs 9,638 over four FYs: 2017-18 Rs 2,400; 2019-20 Rs 4,185; 2025-26 Rs 1,339; 2026-27 Rs 1,714. That is the first non-zero A per stay, so a stay with two notes counts once.
    - **Multi-note stays (68).** No stay kept Rs 0 while a later note had a rate. 11 stays kept a lower A than a later note, a total gap of Rs 6,453. That follows the orchestrator's "charge once" rule; it is a note, not a defect.
13. **Should-fix: the `Total` of "Zero by FY and category" is correct arithmetic but now misleading as labelled.** It is still the sum of its three columns, so it counts entries (notes and zero bills), not stays. Every other table in the report now counts stays under the same word, "events": the chart "Zero-rate events by FY", "Zero by month › Events", "Zero by room › Events", "Reasons ranking › Events" and "Zero vs receipts". On the real extract the ten-year sum of that `Total` is **614**, while the chart and the event list show **454**. In 2018-19 the table shows 104 and the chart 62, under the same word. A reader will take one of them for an error. **Right:** keep the counting, which is what the workbook compares, and change only the labels, on both twins. For example, rename the `Total` column "Total entries", retitle the chart "Zero-rate stays by FY" and rename the stay-level `events` columns to "Stays". Add one sentence to the method note: a stay with a zero bill and a "-> 0" note counts in two columns of the category table, and a stay with two notes counts twice; every other table counts each stay once. This is a label-only change to the zero-rate golden; no number moves.
14. **Note: the placeholder stay for a hall-only stay is still not under a twin check.** A "-> 0" note on a stay the rooms study leaves out builds a placeholder stay (prototype `{…,nights:1,ratePaise:c.fromPaise,…}`, server `new AnStay(c.Stay, "", c.Room, c.Date, c.Date, 1, c.FromPaise, …)`). By reading, the two are the same, but no test on either side and no parity case covers it: the mutation above was not detected. Adding one rate-change event for a stay id that is not in `stays` to `sf3-a2-parity.json` (in `stream-meas-study-a`) would close it.
15. **Note: the DONE file's "Not verified" estimate is wrong.** It says the stay-level tables "lose 6 rows in 4 years". On the real extract they lose 160 rows in 74 stays over 9 FYs (6 zero-bill stays and 68 multi-note stays). Estimate A over ten years falls from Rs 16,67,442.99 to Rs 13,93,983.39 (−Rs 2,73,459.60) and C from Rs 13,159 to Rs 0. After finding 12 is fixed, the DONE file should give the measured figures.
16. **Note: two small text points.** The `Share of total due %` column of the halls rows is the share of the halls subtotal, not of the total due. Either say so in the table title, or compute it on `Total incl. halls`. The golden-diff's "Nothing else in the map changed" should mention `billedRooms` in `dryMetrics`.

## Hygiene (asked for by the orchestrator)

- **No existing golden cell moved:** no `tests/rpt-golden/goldens/*` file and no `fy26-parity.json` change is in the fix round, and both prototype streams pass against them. The first audit already checked the five accepted goldens value by value.
- **No rooms number moved:** in the real-extract before / after runs, only the receivables `summary` and the zero-rate stay-level tables differ; rooms billed, room-nights, occupancy, ADR, repeat, the rooms bad-debt rows and the Bad Debt Schedule are identical.
- **No migration:** no file under `database/migrations` in the fix round.
- **Line endings:** `git diff --stat` and `git diff --stat --ignore-cr-at-eol` both give 11 files, +189 / -41.
- **Personal data:** no 10-digit number in any added line. The new parity fixture uses ids S1-S3, LB1-LB3, LR3 and LH1, guest keys `gS1`… and reason `negotiated`. No real name or mobile appears.

## What I did not check

- I ran no `dotnet test`, no `npm test` (full) and no `npm run build` (PC rule). The C# counts (Meas 195, Reporting 263, Legacy 38, Billing 128, Invoices 63) and the builder's server mutation are taken from the DONE file. The server side of finding 12 is by reading: its stay loop is the same as the prototype's, and the harness builds the input with the server loader's rules.
- I did not re-run the golden harness's comparison against the workbooks (`meas_golden.py`); the zero-rate count was compared with the workbook figures already in the golden-diff table.
- The real-data runs were made through the prototype selectors only, not through `SqlAnalyticsInputSource` on SQL (no `lgc` data on this PC).
