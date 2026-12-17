# SF3 lane A2 `measlegacy`: AUDIT3 (third check, findings 12 to 16 of AUDIT2; Opus, audit only)

Auditor: Opus 5.5, 18 Dec 2026. Branch `claude/sf3-measlegacy`, fix round 2 = `6a794da9..1ee6782c`: 3 commits, 13 files, +87 / -33. The audit changed no code and no test. Scratch scripts and outputs were kept outside the repository and deleted, and nothing from the legacy extract was written into the repository.

## Verdict: **PASS WITH NOTES**

Findings 12 to 16 are all closed. On the real extract I get exactly the builder's figures, and the new rule is the same on both twins. One new should-fix remains about estimate B (finding 17). It does not hold the merge: B is labelled an estimate, the fix is a small change on each twin, and no other number depends on it. The orchestrator can take it into a follow-up or one more short round. Findings 18 and 19 are notes.

## How I checked

- **Reading.** I read the full diff and the surrounding code of `legacy-zero.ts` and `LegacyZero.cs`, the new tests on both sides, the parity writer, the evidence files and the server loader's stay ids.
- **Type check and tests.** `npx tsc --noEmit` is clean. `node tests/_one.mjs tests/stream-sf3-measlegacy.mjs tests/stream-meas-study-a.mjs` gives 29 passed, 0 failed. `git status` was clean afterwards, so the committed `sf3-a2-parity.json` and `fy26-parity.json` are byte for byte what the prototype writes today.
- **Goldens, text only.** For the three accepted goldens and `fy26-parity.json`, I parsed the `6a794da9` and `1ee6782c` versions and walked every leaf. Structure, leaf count and every number are equal: management-pack 3,852 leaves, receivables-bad-debt 278, zero-rate-complimentary 124, fy26-parity 41,554. Only strings differ: the chart title "Zero-rate events by FY" became "Zero-rate stays by FY", one sentence was added to the method note, and one sentence was added to the receivables summary title.
- **Mutation check of the parity case.** I built prototype bundles in scratch, with one rule changed in memory per bundle and no repository file touched. Each ran on the committed `sf3-a2-parity.json` input and was compared with its `expected`.

  | Change on one side | Result |
  |---|---|
  | none (baseline) | equal |
  | rule 12 off (kept row stays at Rs 0) | detected |
  | last non-zero A wins instead of the first | detected |
  | `short` not recomputed | detected |
  | placeholder stay (hall stay) given 2 nights | **detected** (was not detected in AUDIT2) |
  | placeholder stay dropped | detected |
  | de-duplication off | detected |
  | `Total entries` label back to `Total` | not detected (finding 19) |

- **Real extract, before and after fix round 2 (totals only).** I ran a scratch copy of `tools/legacy/meas_golden_lgc.mjs` on `LG-EXTRACT\20261101-0531`, all ten FYs, once at `1ee6782c` and once with `legacy-zero.ts` swapped in memory for its `6a794da9` text. Both runs gave 26,981 stays (26,981 unique ids), 25,381 bills, 32,054 receipts, 34 rooms and 21 reports, none failed.

## Findings 12 to 16

| # | Status | Evidence |
|---|---|---|
| 12 Kept row at Rs 0 | **Closed** | Same rule on both twins. The kept row is the stay-loop row, or the first note row. On a later duplicate note, if the kept row's expected charge is 0 and that note's A is above 0, the kept row takes A × nights, and `short` is recomputed from it. The prototype changes the kept object in place; the server replaces the record in `evs` and in `kept`. Because the condition `expected == 0` is no longer true after the first change, the **first** non-zero A in note order wins on both sides. Tests with a stay rate of 0: prototype `3d` and C# `SF3_A2_a_stay_with_its_own_rate_0_...` (A = B = C = Rs 4,000), plus stay S4 in `sf3-a2-parity.json`. **Real extract:** 454 rows, 0 duplicate stays, 0 rows with expected Rs 0 (6 before). Estimate A is **Rs 14,03,621.39** (was Rs 13,93,983.39). Estimate C is **Rs 9,638.00**: 2017-18 Rs 2,400; 2019-20 Rs 4,185; 2025-26 Rs 1,339; 2026-27 Rs 1,714. Estimate B is the same Rs 9,638.00. The `Zero rate` count is unchanged (95, 104, 67, 35, 51, 66, 28, 73, 58, 31 = the workbook). Between the two runs, row values change only in `zero-events`, `zero-by-month` and `revenue-given-up`. All other differences are labels and titles. This matches the builder's figures exactly. |
| 13 Entries vs stays | **Closed** | Both twins now read `Total entries`, "Zero-rate stays by FY", `Stays` in zero by month, zero by room and reasons ranking, and the same added method-note sentence. The column keys are unchanged (`total`, `events`), so exports and goldens keep their keys. No number moved in any of the three goldens or in `fy26-parity.json`, checked leaf by leaf. |
| 14 Placeholder stay | **Closed** | `HS1` (room CONAC, "9000 -> 0", not in `stays`) is in the parity input. A change to the placeholder's nights is now detected. Both sides read it as one zero-events row of 1 night × Rs 9,000. |
| 15 DONE figures | **Closed** | The DONE file gives the real-extract figures. They agree with mine: 614 → 454 rows; 160 duplicate rows in 74 stays; A Rs 16,67,442.99 → Rs 13,93,983.39 → Rs 14,03,621.39; C Rs 9,638.00 with the four-year split. The two differences it quotes check out: Rs 2,63,821.60 and Rs 9,638.00. The 11 stays with a Rs 6,453 gap are noted as by design. |
| 16 Share label, map line | **Closed** | The summary title says "halls rows: share of the halls subtotal" on both twins. The golden-diff map line now names `billedRooms` in `dryMetrics`. |

## Is estimate B right after the recompute? (orchestrator's question)

**For the rows that rule 12 changes, yes.** B is "shortfall against the bill" = expected − billed room charge, per stay with a bill. For the six zero-bill stays the expected charge is now the rate before the change, and the bill is Rs 0. So the shortfall equals the expected charge, and B = C = Rs 9,638 is correct for them. Leaving `short` at 0 there would have contradicted B's own definition.

**B as a whole is still incomplete**, as finding 17 explains.

## New findings

17. **Should-fix: estimate B leaves out the shortfall of stays that are kept through a "-> 0" note and do have a room charge.** `legacy-zero.ts` line 27 and `LegacyZero.cs` line 35.
    - **What happens.** A note row is always created with `short: 0`, even when the stay has a bill. Only rows that come from the stay loop, or that rule 12 rewrites, get a shortfall. This has been so since the first lane commit. It became visible now that B is no longer 0 everywhere.
    - **Real extract.** 66 kept note rows have a bill whose room charge is above 0 but below the expected charge. Together they hold **Rs 1,27,295.81** of shortfall over ten years, and B shows none of it. So B is Rs 9,638 where its definition gives about Rs 1,36,934.
    - **Twins.** Both sides behave the same, so it is not a parity defect.
    - **Right.** Choose one, on both twins:
      - give a note row with a bill `short = max(0, expected − bill room charge)`, as the stay loop does, then add one test per side (stay rate 2,000, bill room charge 1,000 for 2 nights, one "2000 -> 0" note gives B = Rs 3,000); or
      - narrow B's label to the rows it really covers, for example "B: shortfall against the bill (zero-bill and complimentary stays)".

      The first matches the label as written. Either is a small change. The zero-rate golden and the parity file move only if the fixtures have such a stay (the parity S3 row has room charge 4,000 = expected 4,000, so it would not move).
18. **Note: the server's `kept` map throws on a duplicate stay id; the prototype's does not.** `evs.ToDictionary(e => e.Stay.Id, …)` in `LegacyZero.cs` line 27 raises an exception if two stay-loop events share a stay id. The prototype's `new Map(...)` keeps the last one. Stay ids are unique by construction: the loader gives a second room of a legacy stay the id `<base>/<room>`, and live ids are booking numbers. On the extract they are unique (26,981 of 26,981), so this cannot happen today. Building it with the indexer (`kept[id] = e`) would make the twins behave the same even then.
19. **Note: the parity case compares column keys and cell values, not labels or titles.** A label changed on one side only, such as `Total entries`, would not fail it; my mutation was not detected. I read the labels on both twins and they are the same. The goldens pin the prototype's texts; nothing pins the server's. This is how the parity test was designed from the start, not something this round introduced.

## Hygiene

- **No rooms number moved:** between the before and after real-extract runs, only `zero-events`, `zero-by-month` and `revenue-given-up` change values. Every other report, including all rooms tables and the bad-debt rows, is unchanged or changes only in a title.
- **No migration:** no file under `database/migrations` in the round.
- **Line endings:** `git diff --stat` and `--ignore-cr-at-eol` both give 13 files, +87 / -33.
- **Personal data:** no 10-digit number in any added line. The new fixture rows use S4, LB4, HS1, CONAC and guest key `gS4`.

## What I did not check

- I ran no `dotnet test`, full `npm test` or `npm run build` (PC rule). The C# results (Meas 196, Reporting 263), the server mutation and the golden-harness comparison with the workbooks (71 lines ok) are the builder's. The server side of rule 12 is checked by reading; the parity case pins it cell by cell.
- The real-extract runs used the prototype selectors with the harness loader, not `SqlAnalyticsInputSource` on SQL (no `lgc` data on this PC).
