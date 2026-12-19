PASS WITH NOTES — all five should-fix findings of `sf3-yieldtest-AUDIT.md` are fixed; switch OFF still changes nothing; no blocker, no new should-fix.

# SF3 lane B3 `yieldtest` — Opus re-check after fix round 1

- Branch `claude/sf3-yieldtest`, re-checked head `8d8526dc` (fix round 1), previous audit head `50d4c837` (audit file `98f79f86`). Scope: the fixes only (`git diff 50d4c837..8d8526dc`, 11 files, +168 / −29) and the DONE file's "Fix round 1" section. No product code or test changed by this re-check.

## Findings of the first audit, one by one

| # | Finding (AUDIT) | What changed | How I checked | Result |
|---|---|---|---|---|
| 1 | Page showed only the biased 7-day view; no plain "not this hotel's rules" | `BacktestPage.tsx` lines 23–30: a bold note at the top ("Example rules, not this hotel's own rules … not money the hotel would have earned … Re-run with the hotel's own rules before turning the switch on"); the demonstration tables show the **same-night view first**, then the 7-day view; a line says the old-years back-test is a separate document, `-lead0` read first, the 7-day one overstates. Both reports start with a "Read this first" block naming their view | Read the diff; `YLDBT_DEMO` order is lead 0 then 7; re-ran the tool on the real extract (both views) through the lock: both `.md` and `.csv` **identical** to the committed files, banner included | Fixed |
| 2 | "No rate ever fell" presented as a finding | DONE §2 first bullet, both report banners and the page note now say a fall is impossible in this back-test and every rise is a night history called busy that sold under 40 % | Read the diff and the regenerated reports | Fixed |
| 3 | Real legacy totals compiled into every build | `yield-backtest-summary.ts` now holds only the fictional FY26 rows (both views); `--write-fixture` writes only the fixture; new test `[SF3-YT] no figure of the legacy back-test is in the app` reads the twenty legacy revenue totals (paise) from the committed CSV and scans every source file and the built pages | Mutation in a scratch copy: a legacy total appended to the fixture → the test **fails** ("legacy figure 282860000 found …"). Searched the built `dist/index.html` and `Hotel Control Centre.html` in the worktree (built 19 Dec 13:15): 0 hits | Fixed (see note 1 on the test's reach) |
| 4 | Prototype floor rule untested | New test `on the books still set the minimum` (18 of 23 booked after the as-of date, curve alone below 18 → 78 %, ₹2,200) | Mutation `sold = f.rooms` in `yldOccCurve`, scratch copy: the new test **fails** (`0 !== 78`); clean copy 18/18 | Fixed |
| 5 | Switch ON ~70× slower | `yldOccCurve` takes the stays and per-night counts from a per-state `WeakMap` memo and passes `counts` to `fcForecastNight`; percentage now `round(sold*100/sellable)` (my note 6) | Built 8e3e957b, 50d4c837 and 8d8526dc from `git archive` and hashed (below). FY26, 120-night calendar ON: **2,087 ms → 183 ms** | Fixed; results unchanged |

### Speed fix changed no result (hashes, first 16 hex of SHA-256 of the JSON)

| | 8e3e957b (base) | 50d4c837 (before fix) | 8d8526dc (after fix) |
|---|---|---|---|
| BASE calendar 30 / 120 nights, OFF | 9257573bad15a584 / 983e58bab4ae9166 | same | same |
| FY26 calendar 30 / 120 nights, OFF | c5cf9eec1df27649 / a4b77de6742596c6 | same | same |
| `yldSummary` OFF (both) | 43befbca94e8a55c | same | same |
| BASE calendar 120 ON / quote ON / plan ON | (no switch) | ea7ea091b47e996f / 3c246a70274b93df / fba8850120a47a4e | **same** |
| FY26 calendar 120 ON / quote ON / plan ON | (no switch) | 9fdc22e0c8a6e5f5 / 9206b6e9804cb742 / 41bab7913be13c39 | **same** |

Switch OFF still equals the base byte for byte; switch ON gives the same figures before and after the speed fix.

### FeatureGateHttpTests pinned list

`08 Production/tests/Hcc.Configuration.Tests/Sql/FeatureGateHttpTests.cs` line 47: only `DismissCustomerMergePair` and `ReverseCustomerMergeDismissal` added to the CRM list, nothing removed or reordered otherwise. Both route names first appear in the server code in `e5bb98d4` ("SF3 smallfix …", stage A lane A3), which is an ancestor of the lane base `8e3e957b`. `dotnet test tests/Hcc.Configuration.Tests --filter FullyQualifiedName~FeatureGateHttpTests` through the lock: **5 / 5 passed**.

## Notes (none blocks the merge)

1. **The leak test checks only the raw paise totals.** It looks for the twenty "revenue before / after" values as plain digits. A copy written in rupees (`₹28,28,600.00`) or rounded is not caught (scratch mutation: test stays green). Enough as a tripwire for the `--write-fixture` path, which is the realistic way back in.
2. **Branch history still holds the old fixture** (commits `39f0b237`…`50d4c837`). This adds no exposure the repository does not already have: the same per-year figures are deliberately committed in the evidence reports, and builds come from the tree. Squashing at merge is optional, not needed for this finding.
3. **The memo relies on states never being changed in place** (copy-on-write, a project rule). A caller that edits a state object after a yield read would get stale curve figures. True of the app; tests build their states before the first read.
4. **The speed test uses wall-clock budgets** (first calendar < 300 ms, repeat < 150 ms). Measured far below (builder 36 ms; my 120-night ON run 183 ms), but it could flake on a heavily loaded PC during a full run.
5. **The integer-percentage change has no test of its own** (scratch mutation back to the float form: tests stay green; only 23 of 40 rooms differs, not reachable at 33 or 23 rooms). Accepted.
6. Earlier notes 7, 8, 9, 10 and 12 stand as disclosed in the DONE file (no same-bookings twin fixture for the curve percentage; the page's next-30 table is the prototype's computation in server mode; no server endpoint; separate-connection curve read; wide table on the phone, for the stage-D screens pass). The server still reloads the reservation history on every `LoadInputsAsync` while the switch is ON (follow-up, disclosed).

## What I ran myself

- Built the prototype mock bundle from `git archive` of 8e3e957b, 50d4c837 and 8d8526dc in a scratch folder and hashed OFF and ON outputs (table above).
- Ran `stream-sf3-yieldtest.mjs` in scratch copies: clean 18/18; mutations floor-removed (1 fail), legacy total in fixture (1 fail), rupee-formatted total (0 fail, note 1), float percentage (0 fail, note 5).
- In the worktree: `HCC_TEST_ONLY=stream-sf3-yieldtest node tests/run-all.mjs` → 74/74 passed (includes the new tests and the built-page scan); `npx tsc --noEmit` → exit 0; searched both built pages for legacy totals → 0.
- Through `tools\Invoke-Serialized.ps1`, one at a time: `FeatureGateHttpTests` (5/5); `tools/yield-backtest.mjs` on the real legacy extract, lead 7 and lead 0, output to scratch → all four files identical to the committed ones.
- `git diff --stat` with and without `--ignore-cr-at-eol`: 50d4c837..8d8526dc 11 files +168/−29 both; 8e3e957b..8d8526dc 33 files +1616/−20 both.

## What I did not run

- `Hcc.Yield.Tests` (no server product file changed in this round; 52/52 at the first audit), the rest of `Hcc.Configuration.Tests` (the timing-sensitive `Concurrent_changes…` failure the DONE file reports is not from this lane and was not re-run), `Hcc.Meas.Tests`, `Hcc.Reporting.Tests`, the full `npm test`, `npm run build`, `dotnet build Hcc.slnx`.
- No browser, phone or emulator look at the page.
- The builder's own speed timings were not re-measured in their exact form (I timed a 120-night calendar instead).

Worktree left clean; scratch files deleted.
