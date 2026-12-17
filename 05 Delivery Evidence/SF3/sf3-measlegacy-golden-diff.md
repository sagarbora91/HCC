# SF3 A2 `measlegacy`: legacy golden, expected differences per financial year

Written 17 Dec 2026 by the Sonnet builder of lane A2. **STATUS: MEASURED 17 Dec 2026 (evening).** The legacy golden was run through tools/meas-legacy-golden.ps1 -Extract on LG-EXTRACT\20261101-0531, once on claude/sf3 (before, commit ae11e740) and once on this branch (after, head in the DONE file). Amounts are rupees (paise / 100), totals of the whole year, no personal data. The expected-difference rules below are kept as the reasoning; the measured table follows them.

Reference for the reference column: the legacy workbooks in Existing Software\Reports (the harness reads them, nothing is copied here).

## What must NOT change (all ten FYs)

- Room-nights: identical on all ten FYs (10/10 exact on 7 Nov).
- Occupancy: identical on all ten FYs (10/10 within 0.5 points on 7 Nov).
- ADR: identical on all ten FYs (10/10 within 0.1 % on 7 Nov).
- Repeat %: identical on all ten FYs (10/10 on 7 Nov).
- The rooms line of billed (`Total billed`, `Net billed`, GST, charged nights) and the rooms bad-debt `Due`: identical in paise except where the bad-debt year moves (answer 2, last column).

Why they cannot move: hall bills never enter `bills`, `stays` or `rooms`; they go to the new optional `halls` list only. `legacy_fy` is read only by the bad-debt tables. Rate-change events are read only by the zero-rate report. The prototype test `[SF3-A2] 1b` pins this on synthetic rows.

## Expected differences per FY

Written from the measurement (the first draft guessed the opposite pair for 2024-25 / 2025-26; the measured data shows that 2024-25 does not move). The Rs 1,05,602.00 that moves is eight bills numbered 2025-26 but dated in 2026-27; the Rs 5,500.00 added to 2025-26 is an unpaid hall bill of 2025-26. All-years rooms bad debt is unchanged (Rs 16,59,272.00); only the year moves.

| FY | billed (`Total billed incl. halls`) | bad debt (`Total due incl. halls`) | zero-rate (`Zero rate` count) |
|---|---|---|---|
| 2017-18 | rooms line unchanged; halls line **+617,894.00** | rooms unchanged; halls line **+54,009.00** | count rises to the workbook's "Set to zero" |
| 2018-19 | rooms line unchanged; halls line **+372,859.00** | rooms unchanged; halls line **+5,550.00** | count rises to the workbook's "Set to zero" |
| 2019-20 | rooms line unchanged; halls line **+487,404.00** | unchanged (no unpaid hall bill; no bill numbered in another year) | count rises to the workbook's "Set to zero" |
| 2020-21 | rooms line unchanged; halls line **+173,823.00** | unchanged (no unpaid hall bill; no bill numbered in another year) | count rises to the workbook's "Set to zero" |
| 2021-22 | rooms line unchanged; halls line **+24,707.00** | unchanged (no unpaid hall bill; no bill numbered in another year) | count rises to the workbook's "Set to zero" |
| 2022-23 | rooms line unchanged; halls line **+70,380.00** | unchanged (no unpaid hall bill; no bill numbered in another year) | count rises to the workbook's "Set to zero" |
| 2023-24 | rooms line unchanged; halls line **+70,972.00** | unchanged (no unpaid hall bill; no bill numbered in another year) | count rises to the workbook's "Set to zero" |
| 2024-25 | rooms line unchanged; halls line **+74,254.00** | unchanged (no unpaid hall bill; no bill numbered in another year) | count rises to the workbook's "Set to zero" |
| 2025-26 | rooms line unchanged; halls line **+18,299.00** | rooms **+105,602.00** (eight bills numbered 2025-26 but dated in 2026-27) and the halls line **+5,500.00** (one unpaid hall bill of 2025-26) | count rises to the workbook's "Set to zero" |
| 2026-27 | rooms line unchanged; halls line **+0.00** (no hall bill) | rooms **-105,602.00** (the same eight bills move to 2025-26) | count rises to the workbook's "Set to zero" |

## Measured, before and after (17 Dec 2026)

**Room-nights, occupancy, ADR and repeat % are identical before and after on all ten FYs** (compared value by value; 0 differences, and all 40 lines are ok against the workbooks). After the change, billed, bad debt and zero-rate equal the workbook reference on all ten FYs (30 of 30 ok). The only remaining mismatch is hall events (0 against 81, 55, 71, 24, 5, 7, 5, 5, 2 and 0): a rough count by owner answer 6, not one of A2's moves.

| FY | billed before | billed after | reference | bad debt before | bad debt after | reference | zero-rate before | after | reference |
|---|---|---|---|---|---|---|---|---|---|
| 2017-18 | 4,596,129.00 | 5,214,023.00 | 5,214,023.00 | 105,131.00 | 159,140.00 | 159,140.00 | 57 | 95 | 95 |
| 2018-19 | 7,539,274.00 | 7,912,133.00 | 7,912,133.00 | 142,903.00 | 148,453.00 | 148,453.00 | 75 | 104 | 104 |
| 2019-20 | 7,042,580.00 | 7,529,984.00 | 7,529,984.00 | 104,772.00 | 104,772.00 | 104,772.00 | 37 | 67 | 67 |
| 2020-21 | 3,260,607.00 | 3,434,430.00 | 3,434,430.00 | 11,830.00 | 11,830.00 | 11,830.00 | 19 | 35 | 35 |
| 2021-22 | 7,961,221.00 | 7,985,928.00 | 7,985,928.00 | 68,782.00 | 68,782.00 | 68,782.00 | 38 | 51 | 51 |
| 2022-23 | 10,871,297.00 | 10,941,677.00 | 10,941,677.00 | 21,022.00 | 21,022.00 | 21,022.00 | 42 | 66 | 66 |
| 2023-24 | 7,625,473.00 | 7,696,445.00 | 7,696,445.00 | 77,937.00 | 77,937.00 | 77,937.00 | 26 | 28 | 28 |
| 2024-25 | 7,833,182.00 | 7,907,436.00 | 7,907,436.00 | 359,550.00 | 359,550.00 | 359,550.00 | 17 | 73 | 73 |
| 2025-26 | 8,675,368.00 | 8,693,667.00 | 8,693,667.00 | 474,030.00 | 585,132.00 | 585,132.00 | 30 | 58 | 58 |
| 2026-27 | 5,185,292.00 | 5,185,292.00 | 5,185,292.00 | 293,315.00 | 187,713.00 | 187,713.00 | 14 | 31 | 31 |

- billed: before the harness compared rooms only and missed the reference by exactly the hall bills in nine FYs (2026-27 had none); after, rooms + halls = reference.
- bad debt: 2025-26 gains 111,102.00 = 105,602.00 (eight bills numbered 2025-26, dated in 2026-27; answer 2) + 5,500.00 (an unpaid hall bill of 2025-26); 2026-27 loses the 105,602.00; 2017-18 and 2018-19 gain their unpaid hall bills (54,009.00 and 5,550.00).
- zero-rate: before, the stay-rate proxy counted 14 to 75 a year; after, the count of Rate changed A -> 0 entries equals the workbook on all ten FYs. The first run of the new rule was 5 short on three FYs (3, 1, 1): rate-change notes on stays the rooms study leaves out (hall stays) were dropped. Fixed in commit 6246b362 (both loaders, prototype and server selector), then 10 of 10.
- Mismatch lines before: 32 (9 billed, 4 bad debt, 10 zero-rate, 9 hall events); after: 9 (hall events only).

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
- `tools/legacy/meas_golden_map.json`: `billed` now compares the column `Total billed incl. halls`, `badDebt` the column `Total due incl. halls`. The `dryMetrics` list gained `billedRooms` (rooms-only `Total billed`, so a later change to the rooms line shows in the dry output). Nothing else in the map changed.

## How the table was produced (this PC only; legacy data stays outside the repo)

```
pwsh -NoProfile -File tools\Invoke-Serialized.ps1 -WorkingDirectory "<worktree>" -Label sf3-measlegacy -Command "pwsh tools\meas-legacy-golden.ps1 -Extract 'E:\Projects\HCC\Existing Software\LG-EXTRACT\20261101-0531'"
```

Run once on a scratch worktree of claude/sf3 (before) and once on this branch (after); the per-FY lines (ok / MISMATCH metric FY: hcc=… ref=…) give the two columns.
