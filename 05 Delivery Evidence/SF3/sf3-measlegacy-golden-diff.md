# SF3 A2 `measlegacy`: legacy golden, expected differences per financial year

Written 17 Dec 2026 by the Sonnet builder of lane A2. **STATUS: the legacy golden re-run was NOT executed (PC busy).** ETP's ConformanceRunner processes (6 to 13 of them) ran on this PC for the whole 30-minute wait that the task allows (17:50 to 18:21), so the re-run through `tools/meas-legacy-golden.ps1 -Extract` was not started (heavy-job rule of 17 Dec). This file therefore lists the differences the three owner answers are *expected* to produce, per FY, with the rule behind each. **It holds no measured before / after paise.** The auditor or the orchestrator fills the numbers from the command at the end of this file; every difference that does not fit a row below is a bug.

Reference for the "before" column: MEAS-DONE.md section 5 (7 Nov 2026 run on `LG-EXTRACT\20261101-0531`).

## What must NOT change (all ten FYs)

- Room-nights: identical on all ten FYs (10/10 exact on 7 Nov).
- Occupancy: identical on all ten FYs (10/10 within 0.5 points on 7 Nov).
- ADR: identical on all ten FYs (10/10 within 0.1 % on 7 Nov).
- Repeat %: identical on all ten FYs (10/10 on 7 Nov).
- The rooms line of billed (`Total billed`, `Net billed`, GST, charged nights) and the rooms bad-debt `Due`: identical in paise except where the bad-debt year moves (answer 2, last column).

Why they cannot move: hall bills never enter `bills`, `stays` or `rooms`; they go to the new optional `halls` list only. `legacy_fy` is read only by the bad-debt tables. Rate-change events are read only by the zero-rate report. The prototype test `[SF3-A2] 1b` pins this on synthetic rows.

## Expected differences per FY

| FY | billed (`Total billed incl. halls`) | bad debt (`Total due incl. halls`) | zero-rate (`Zero rate` count) |
|---|---|---|---|
| 2017-18 | rooms line unchanged; + halls line (hall bills of the FY, total incl. GST). Before: 9 of 10 FYs missed the reference by exactly the hall bills. After: = reference. | unpaid hall bills of the FY appear as the halls bad-debt line (7 Nov: the 2017-18 miss was unpaid halls) | before 0 (proxy); after = workbook "Set to zero" events of the FY |
| 2018-19 | same | same (7 Nov: unpaid halls) | same |
| 2019-20 | same | rooms unchanged; halls line if any hall bill is unpaid | same |
| 2020-21 | same | same | same |
| 2021-22 | same | same | same |
| 2022-23 | same | same | same |
| 2023-24 | same | same | same |
| 2024-25 | same | **gains** the rooms bad debt of bills numbered in 2024-25 but dated in 2025-26 (answer 2); + halls line | same |
| 2025-26 | same | **loses** the same amount (bills numbered 2024-25, dated 3 Apr 2025 or later) and any bills numbered 2026-27 dated before April 2026 move the other way; + halls line | same |
| 2026-27 | same | filed by the number year: bills numbered 2026-27 stay here; the two-year sum 2025-26 + 2026-27 differs from before only by hall bills | same |

Each difference and its owner answer:

| Moves | Because | Owner answer |
|---|---|---|
| billed gains a halls line | hall bills are shown as their own line, not mixed into rooms; `Total billed incl. halls` = rooms + halls = the reference (Year Comparison "Total billed") | 1, 3 |
| bad debt gains a halls line | unpaid hall bills are their own bad-debt line; DEC-265 holds (bad debt, never an opening receivable) | 1, 3 |
| bad debt moves between 2024-25 / 2025-26 / 2026-27 | filed under `legacy_fy`, the year on the bill number, as the old workbook | 2 |
| zero-rate count | one `Zero rate` event per "Rate changed A -> 0" entry of a stay note, dated at check-out (arrival when none), duplicates out; replaces the stay-rate proxy for legacy stays | 6 |
| hall events | **unchanged and still a mismatch** (rough count, owner answer 6); not in A2's three named moves | 6 |

## Golden harness changes (so the comparison reads the new lines)

- `tools/legacy/meas_golden_lgc.mjs`: hall bills go to `halls`, bills carry `legacyFy`, "Rate changed A -> B" stay notes become `rateChanges` (same regex as the workbook builder and as `legacy_rules.parse_rate_changes`).
- `tools/legacy/meas_golden_map.json`: `billed` now compares the column `Total billed incl. halls`, `badDebt` the column `Total due incl. halls`. Nothing else in the map changed.

## How to produce the measured table (this PC only; legacy data stays outside the repo)

```
pwsh -NoProfile -File tools\Invoke-Serialized.ps1 -WorkingDirectory "<worktree>" -Label sf3-measlegacy -Command "pwsh tools\meas-legacy-golden.ps1 -Extract 'E:\Projects\HCC\Existing Software\LG-EXTRACT\20261101-0531'"
```

Run it once on `claude/sf3` (before) and once on this branch (after); the per-FY lines (`ok` / `MISMATCH metric FY: hcc=… ref=…`) fill the two columns above.
