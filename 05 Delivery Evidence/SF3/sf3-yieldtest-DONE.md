# SF3 lane B3 `yieldtest` — DONE

Branch `claude/sf3-yieldtest` (cut from `claude/sf3` `8e3e957b`). Built by a Sonnet session. **Not audited yet** (Opus audit follows). Nothing merged, nothing pushed to `main`.

**The price switch is OFF everywhere. This lane changes no posted rate, no tariff row and no seed.** The owner flips the switch after reading the back-test.

## 1. What the owner needs to know (plain words)

- A new Master configuration switch **`yld.useRealCurve`** (group "measure", Owner-only, boolean, **default OFF**). OFF: every suggested rate, quote and tariff proposal is exactly what it was before this lane (proved by a pinned hash on the prototype and by existing goldens plus a SQL comparison on the server). ON: the occupancy percentage that the yield rules use (season → weekday → occupancy rules → guard → rounding) comes from the **real demand curve** (same weekday last two years, pickup, events) instead of "rooms on the books or the simulated forecast". The manual override still wins; the guard floor and ceiling still clamp; rounding is unchanged; the explanation line says `occupancy source: real demand curve`.
- A **back-test** over the ten legacy financial years (2017-18 … 2026-27 to the 30 Oct 2026 cut-over) plus the prototype FY26 fixture (fictional). Per year: nights, mean occupancy before → after, mean change per suggested rate (₹ and %), how many rates would rise / fall / stay, nights clamped by the guard, and **what the same sold nights would have earned at the suggested rates** under each rule set. That last figure is *not* a forecast of real revenue: no guest is assumed to react to a price.
- A **before / after table for the next 30 nights** (in the report file for the legacy cut-over and for the fixture, and live on the Owner's page from the hotel's own data).

### Where the report is and how to produce it

- Report (read this): `05 Delivery Evidence/SF3/yield-backtest-2026-12-19.md` (+ `.csv`), each night judged **7 days before** it. Second view, each night judged **on the night itself**: `yield-backtest-2026-12-19-lead0.md` / `.csv`. Aggregates only: no guest, booking, name or mobile number is in any committed file.
- Owner page: **Rate back-test** (nav "REVENUE & SALES", Owner only; phone and desktop). It shows the switch state ("the switch is OFF; the owner decides"), the per-FY table (from the committed aggregate figures `03 Prototype/src/fixtures/ext/yield-backtest-summary.ts`) and the next 30 nights live from the hotel's own data. It has **no switch button**; a link goes to Master configuration.
- Re-run (this PC only, needs the legacy extract; heavy job, one at a time):

```
pwsh -NoProfile -File "E:\Projects\HCC\worktrees\sf3-yieldtest\tools\Invoke-Serialized.ps1" -WorkingDirectory "<worktree>\03 Prototype" -Label sf3-yieldtest -Command 'node ../tools/yield-backtest.mjs --extract "E:\Projects\HCC\Existing Software\LG-EXTRACT\20261101-0531" --date <yyyy-mm-dd> [--lead 7] [--write-fixture]'
```
  Without `--extract` it runs the fictional FY26 fixture only. It ran in 18 seconds here. `--write-fixture` rewrites the aggregate figures the page shows (lead 7 only).

## 2. Back-test figures (legacy extract `20261101-0531`, 19,649 room-stays, 33 rooms; read in place, never copied)

Rules used are **the prototype fixture's illustrative yield rules** (occupancy ≥ 80 % +10 %, ≥ 90 % +15 %, < 40 % −10 %; weekday Fri +5 %, Sat +10 %; guard −20 % … +40 %; rounded to ₹50) because the hotel's own rules live in its database, not in the legacy data. Base rate per room type and year = the median booked rate that year. Re-run with the real rules before the owner decides (see "Not verified").

**Judged 7 days before each night (the named deliverable)** — "before" is today's `yldOcc` (rooms on the books), "after" the real curve:

| FY | Occupancy before → after | Mean change per rate | Rise / fall / same | Sold nights | Same nights at today's rules | Same nights at the real curve | Difference |
|---|---|---:|---|---:|---:|---:|---:|
| 2017-18 (from 2 Jul) | 1.1 % → 26.4 % | ₹17.26 (1.18 %) | 116 / 0 / 976 | 2,216 | ₹28,28,600 | ₹28,64,300 | +₹35,700 (1.26 %) |
| 2018-19 | 0.4 % → 25.4 % | ₹13.87 (0.87 %) | 116 / 0 / 1,344 | 3,326 | ₹46,08,250 | ₹46,61,950 | +₹53,700 (1.17 %) |
| 2019-20 | 0.7 % → 28.5 % | ₹33.74 (1.88 %) | 248 / 0 / 1,216 | 2,974 | ₹44,76,400 | ₹45,87,550 | +₹1,11,150 (2.48 %) |
| 2020-21 | 0.9 % → 26.2 % | ₹25.99 (1.60 %) | 216 / 0 / 1,244 | 1,650 | ₹22,67,800 | ₹23,06,500 | +₹38,700 (1.71 %) |
| 2021-22 | 0.9 % → 16.1 % | ₹5.21 (0.32 %) | 44 / 0 / 1,416 | 4,030 | ₹56,40,050 | ₹56,58,900 | +₹18,850 (0.33 %) |
| 2022-23 | 1.8 % → 31.8 % | ₹65.51 (3.68 %) | 484 / 0 / 976 | 4,806 | ₹78,09,550 | ₹80,85,500 | +₹2,75,950 (3.53 %) |
| 2023-24 | 0.4 % → 39.3 % | ₹99.11 (5.37 %) | 696 / 0 / 768 | 2,815 | ₹44,30,500 | ₹46,77,500 | +₹2,47,000 (5.57 %) |
| 2024-25 | 2.0 % → 27.2 % | ₹16.78 (0.85 %) | 116 / 0 / 1,344 | 2,876 | ₹49,79,050 | ₹50,30,650 | +₹51,600 (1.04 %) |
| 2025-26 | 1.3 % → 23.4 % | ₹4.93 (0.24 %) | 32 / 0 / 1,428 | 2,967 | ₹51,42,350 | ₹51,55,250 | +₹12,900 (0.25 %) |
| 2026-27 (to 30 Oct) | 1.3 % → 23.0 % | ₹5.34 (0.26 %) | 20 / 0 / 832 | 1,650 | ₹30,06,900 | ₹30,15,950 | +₹9,050 (0.30 %) |

**Judged on the night itself (lead 0)** — a fairer "before" because stays that have arrived are on the books:

| FY | Occupancy before → after | Mean change per rate | Rise / fall / same | Difference at the sold nights |
|---|---|---:|---|---:|
| 2017-18 | 28.4 % → 34.3 % | ₹11.90 (0.80 %) | 80 / 0 / 1,012 | +₹18,900 (0.64 %) |
| 2018-19 | 28.8 % → 33.7 % | ₹7.19 (0.44 %) | 60 / 0 / 1,400 | +₹14,100 (0.29 %) |
| 2019-20 | 25.4 % → 33.3 % | ₹13.66 (0.75 %) | 100 / 0 / 1,364 | +₹32,950 (0.70 %) |
| 2020-21 | 14.2 % → 29.2 % | ₹14.86 (0.91 %) | 124 / 0 / 1,336 | +₹9,900 (0.42 %) |
| 2021-22 | 34.6 % → 35.8 % | ₹0.96 (0.06 %) | 8 / 0 / 1,452 | +₹3,100 (0.05 %) |
| 2022-23 | 41.2 % → 46.4 % | ₹23.25 (1.23 %) | 172 / 0 / 1,288 | +₹54,750 (0.64 %) |
| 2023-24 | 24.1 % → 40.8 % | ₹84.26 (4.50 %) | 592 / 0 / 872 | +₹1,78,250 (3.92 %) |
| 2024-25 | 24.2 % → 32.4 % | ₹11.54 (0.57 %) | 80 / 0 / 1,380 | +₹27,250 (0.53 %) |
| 2025-26 | 24.4 % → 28.7 % | ₹0.00 | 0 / 0 / 1,460 | ₹0 |
| 2026-27 (to 30 Oct) | 23.3 % → 28.0 % | ₹0.00 | 0 / 0 / 852 | ₹0 |

Reading it honestly:

- **A fall is impossible in this back-test, so the zeros in the "fall" column are not a finding** (fix round 1, audit finding 2): no simulated forecast exists for past nights, so "before" is only the rooms on the books and "after" is never lower. Every rise is a night that history called busy but that sold under 40 %, priced as if the same guests had paid more. Most nights stay in the same tier, so most rates do not change (the "same" column).
- **The guard never clamped** (0 → 0 in every year): the fixture's ±20 % / +40 % guard is wider than any single tier step here.
- The biggest effects are 2022-23 and **2023-24** (+3.5 % to +5.6 % at the sold nights with the 7-day view; +3.9 % in 2023-24 with the same-night view): these are the years the hotel ran above 40 % on some nights, so the "< 40 % −10 %" tier is lifted more often.
- The **7-day view is biased**: the old software has no booking date, so a stay counts as "on the books" only from the day the guest arrives; at 7 days ahead almost nothing is on the books (1 % occupancy), so "before" always sits in the lowest tier and the gain is overstated. The same-night view is the fairer comparison; there the gain is 0 – 4 % and **zero in the last two years**.
- The first year (2017-18) has no history to learn from: 259 of 273 nights used the "trailing weekday" fallback and 14 had no history at all (CSV columns `curve_trailing`, `curve_none`); from 2018-19 on, the two-year curve is available for all but 77 nights of that year.
- The FY26 fixture (fictional, with booking dates) shows +4.9 % (₹3,33,400 on ₹67,62,500) over 206 nights; it is a demonstration, not a conclusion.
- Not shown anywhere as a forecast: the "same nights at …" columns price sold nights only.

## 3. What was built

### Prototype (`03 Prototype`)
- `src/domain/streams/yield.ts`: block `SF3-YIELDTEST`: `yldUseRealCurve(s)`, `yldOccCurve(s,date)` (real-curve occupancy, independent of the report switch `meas.rev.forecast`), `yldNightMode(s,type,date,real)`; `yldNight` now calls `yldNightMode` with the switch. Only the occupancy source, one `detail` suffix and one explanation part (only when ON) changed inside the function.
- `src/domain/streams/measure.ts`: `yld.useRealCurve` declared beside `yld.restrictionsEnforce` (Owner, boolean, default false) and listed in `MEAS_OTHER`.
- New `src/domain/streams/yield-backtest.ts` (pure back-test: `yldBtPrice` core with yldNight parity, `yldBtContext`, `yldBtNight`, `yldBtRun`, `yldBtNext`, markdown / CSV text), exported through `services/mock/index.ts`.
- New `src/features/yield/BacktestPage.tsx` + registration in `features/yield/register.tsx` (desktop and phone), `navmap.ts` (`PAGE_CATEGORY`), `domain/feature-catalogue.ts`; aggregate figures in `src/fixtures/ext/yield-backtest-summary.ts`.
- `tools/yield-backtest.mjs` (the runner), `tests/stream-sf3-yieldtest.mjs`.

### Server (`08 Production`)
- `Hcc.Domain/Yield/YieldModel.cs`: `YieldInputs` gets an optional last field `RealRooms` (null = switch OFF). `YieldEngine.Occ` / `Night`: when `RealRooms` carries the night, the forecast is the curve's rooms and `Simulated` is false; explanation text as the prototype.
- `Hcc.Application/Yield/YieldPorts.cs`: port `IYieldRealCurve`; `YieldSettings.UseRealCurveKey`; `MeasurementCatalogue`: the switch definition (Owner-only, `Money`, default false).
- `Hcc.Infrastructure.SqlServer/Yield/SqlYieldStore.cs`: optional second constructor parameter; `LoadInputsAsync` fills `RealRooms` from the port (null when no port or switch OFF).
- New `Hcc.Reporting/Reports/MeasRevenue/SqlYieldRealCurve.cs`: reads the switch (unreadable = OFF), then `MeasForecast.ForecastNight` per night from the reservations + events as of the business date (same inputs as the demand calendar). Registered in `HccComposition.cs` and passed to the store in `YieldEndpoints.cs`.
- Because every caller reads `Night().Suggested`, **calendar, quote, publish plan, proposals and the P2 rate query follow the switch automatically**; nothing else was touched (no billing, GST, night posting, override or guard logic).
- Tests: `tests/Hcc.Yield.Tests/Domain/YieldRealCurveTests.cs` (8), `tests/Hcc.Yield.Tests/Sql/YieldRealCurveSqlTests.cs` (3).

## 4. Rule in force, in words

OFF (default): occupancy % = max(rooms on the books, simulated forecast) ÷ sellable rooms, rounded to a whole percent (`yldOcc`) — unchanged. ON: occupancy % = max(rooms on the books, real-curve rooms) ÷ sellable rooms, rounded half away from zero, at most 100 %. Everything after that is unchanged: base → season → weekday → occupancy rules → total clamped to the guard floor / ceiling → `round(base × (10000 + bps) / 10000)` half away from zero → rounded to the guard unit (at least one unit) → manual override wins.

Rounding rule used for the back-test and its twin: `Math.round` on positive paise (= half up = half away from zero), then to the guard unit, minimum one unit; percentages of change are integer basis points (`round(|Δ| × 10000 ÷ Σ before)`), occupancy means in tenths of a percent. Edges tested: ₹1,050.50 → ₹1,051 at unit ₹1, ₹1,050.49 → ₹1,050, a tiny rate → one unit, floor clamp, ceiling clamp.

## 5. Tests (counts)

| Where | Start (base) | End |
|---|---|---|
| `npm test` (prototype, 4 processes) | 3609 (the brief's figure; not re-measured on this branch) | **3625 / 3625 passed** (891 + 920 + 886 + 928) |
| `tests/stream-sf3-yieldtest.mjs` (new) | 0 | 15 |
| `Hcc.Yield.Tests` | 41 (derived: 52 − 11, not measured before the edit) | **52 / 52** (8 domain + 3 SQL new) |
| `Hcc.Meas.Tests` | 197 | **197 / 197** |
| `Hcc.Reporting.Tests` | 263 | **263 / 263** |
| `Hcc.Configuration.Tests` (touched via the feature catalogue) | — | 45 / 47: **2 failures, see below** |

`npx tsc --noEmit`: exit 0 · `npm run build`: exit 0 (dist 5,093 KB) · `dotnet build Hcc.slnx`: 0 warnings, 0 errors.

**`Hcc.Configuration.Tests` — two failures, neither from this lane:** (1) `FeatureGateHttpTests.Gated_command_routes_are_exactly_the_listed_ones…` fails at index 3: expected `ProposeCustomerMerge`, actual `DismissCustomerMergePair` — the route lane A3 `smallfix` added (stage A, already on `claude/sf3`) is missing from that test's pinned list; this lane adds no gated route. (2) `ConfigurationCommandTests.Concurrent_changes_to_one_setting…` failed once in a 47-test run and passed when run again with (1): a timing-sensitive test. The test that this lane did break and fixed, `FeatureCatalogTests.Catalogue_equals_the_golden_generated_from_the_prototype`, passes (see section 7). I did not edit the A3 test: the orchestrator should add `DismissCustomerMergePair` to that list at merge.

### Golden (the same literals on both sides)
Base ₹2,000.00, rules ≥ 70 % +1000 bps, < 40 % −500 bps, guard −2000 / +3000, round ₹1: night X simulated 35 % → **₹1,900**; real curve 72 % (prototype fixture: ≥ 70 %, here 74 %) → **₹2,200**, difference +₹300 (+15.8 %); manual override ₹2,500 → ₹2,500 in both modes; ceiling +1000 with real +1500 → applied +1000, `ceiling`, ₹2,200; switch OFF → ₹1,900.
Back-test hand-worked fixture (4 rooms, every Saturday full for two years, empty otherwise; type A base ₹2,000 ×3 rooms, type B ₹3,000 ×1): before 0 % → ₹1,900 / ₹2,850; after 100 % → ₹2,200 / ₹3,300; sold-night totals ₹8,550 → ₹9,900 (+₹1,350, 15.79 %).

### Tests tied to the byte-identical rule
- Prototype: a hash of `yldCalendar(30 nights)` and `yldSummary` for the BASE and FY26 scenarios, **computed from an extract of HEAD `8e3e957b`** before any edit (`git archive`), pinned in the test, and a positive control showing ON changes the hash.
- Server: the existing `YieldRulesGoldenTests` and SQL calendar tests pass unchanged (the new field defaults to null), plus a SQL test that compares every suggested rate and explanation of a store with the port switched OFF against a store without the port. (There is no hash pinned from HEAD on the server side; the existing goldens are the pin.)

## 6. Mutation checks (each done, test seen failing, mutation reverted, nothing committed)

| Rule | Mutation | Result |
|---|---|---|
| Switch default OFF / byte-identical | `yldUseRealCurve` always true | 5 tests fail (declaration, pinned hash, golden, guard, quote) |
| ON uses the real curve | `yldNightMode` always uses `yldOcc` | 4 fail (golden, one-switch-is-enough, guard, quote) |
| Simulated revenue difference | "after" revenue priced at the "before" rate | 3 fail |
| Rounding | `Math.round` → `Math.floor` in `yldBtRound` | 2 fail (edge test, parity with `yldNight`) |
| "Before" is today's occupancy | before uses the curve | 4 fail |
| Server: ON uses the curve | `YieldEngine.Occ` ignores `RealRooms` | 2 domain tests fail (golden ON, guard) + SQL ON test fails |
| Server: switch read | `SwitchOnAsync` true when no reader | SQL "switch is off when unwired" test fails |
| Owner only | `navRoleOk` lets the Tech admin see the page | `[RBAC] nav · techadmin` fails |

## 7. Existing tests / goldens changed

- `tests/stream-rbac-matrix.mjs`: one row added to the documented-pages table (`'yield-backtest':['OWN', …]`): the test requires every nav page to be listed; the page is Owner only.
- `08 Production/database/feature-catalogue.json` (golden, regenerated with `node tools/feature-catalogue.mjs --write`) and `Hcc.Domain/Configuration/FeatureCatalog.cs`: the page id `yield-backtest` added to feature `revenue.yield` (the golden test compares both).
- `tests/Hcc.Meas.Tests/MeasurementGateTests.cs` `Definitions_are_owner_only_and_valid_keys`: the pinned definition count `6 + 56 + 14 + 6` became `… + 1` for the new switch (a new Master configuration value is in this lane's brief). No other existing test changed.

## 8. Defaults used (owner to confirm)

1. **ON is independent of the report switch `meas.rev.forecast`** — one switch is enough. (The brief said "takes the occupancy from `yldOccReal`", which would silently do nothing while the report switch is off.) `yldOccReal` itself is unchanged.
2. The switch sits in the `measure` group (beside `yld.restrictionsEnforce`) on both sides, Owner-only (`Money`), immediate effect.
3. The curve on the server uses reservations + local events only (as the demand calendar does); the prototype curve uses the FY26 bookings. No legacy stays are fed into the live curve (`yldOccReal` has the same open point; `legacy` stays an optional argument).
4. Back-test rules = the prototype fixture's rules, base = median booked rate per type and year (no tariff history exists for the old years). Each night is judged 7 days before (named deliverable) and also on the night itself.
5. No manual override and no tax in the back-test (an override wins in both modes; tax is not part of the yield base).
6. The page is Owner-only (nav `p:'admin'`, and a second check inside the page).
7. Migrations: none (4979–4981 unused). The switch is a Master configuration value (no table).

## 9. NOT verified

- **The back-test uses illustrative rules.** The hotel's actual occupancy rules, seasons, weekday adjustments and guard are in its database; the figures must be re-run with those before the owner decides. The tool takes the fixture's rules only (a `--rules` file is not built).
- The legacy base rate is the median *booked* rate, which already embeds the hotel's real pricing decisions; the back-test measures rule differences, not what the hotel would have charged.
- The 7-day figures are biased low for "before" (no booking dates in the legacy data); only the same-night view is a fair like-for-like.
- No emulator, phone or desktop visual check of the new page; the DEC-213 / FIT fit-screen checks are the stage-D screens pass. The Owner-only nav rule is covered by the existing RBAC nav matrix (row added) and its mutation check.
- The page's per-FY table is the committed lead-7 aggregate (not recomputed in the app); the live next-30-nights table follows the hotel's own bookings.
- In production (server mode) the prototype page reads the synced state; there is **no server endpoint for the before / after table** (only the switch and the suggestion path were in the brief). The server's yield calendar shows the ON figures once the switch is on.
- `SqlYieldRealCurve` opens its own read connections while a yield command may already hold a transaction: no deadlock was seen in the tests, but a publish with the switch ON under concurrent load was not exercised.
- Not run: `Hcc.Billing.Tests`, `Hcc.Invoices.Tests` (no billing file touched), the full solution test, a gate, any emulator, APK or installer.
- No Opus audit yet.

## 10. For the CA / open questions / contract corrections

- For the CA: none (rates are pre-tax base rates; GST untouched).
- Open question for the owner: **when to flip the switch** (D-7), after reading the same-night view; and whether the rules the report used are the rules the hotel runs.
- Contract paragraphs made wrong by this lane: none. `SF3-CONTRACT.md` §3 says the switch is "declared where `meas-settings` declares the `measure` group" — done as written. §7 B3 golden "real 72 %" is encoded literally on the pure core and the server; the prototype state test lands on 74 % (17 of 23 rooms) and the same ₹2,200.

## 11. Shared files touched (all inside `SF3-YIELDTEST` markers or one-line additions)

`03 Prototype`: `app/navmap.ts` (`PAGE_CATEGORY`, blurb, keywords, one `navRoleOk` line keeping the Tech admin off the page), `domain/feature-catalogue.ts` (page id), `services/mock/index.ts` (one export), `features/yield/register.tsx`. `08 Production`: `database/feature-catalogue.json` + `Hcc.Domain/Configuration/FeatureCatalog.cs` (page id), `Hcc.Api/HccComposition.cs` (one registration), `Hcc.Api/Endpoints/YieldEndpoints.cs` (one line), `MeasurementCatalogue.cs` (one line). No `Hcc.slnx`, migration lock, FIT allow-list, `types.ts` or stylesheet change (no phone-layout file changed: the page is `BacktestPage.tsx`, not `*Mobile.tsx`).

## 12. Decisions proposed (reserved DEC-317–319)

- **DEC-317 (proposed):** The real demand curve may drive suggested room rates only through the Master configuration switch `yld.useRealCurve` (Owner-only, default OFF); the switch is flipped by the owner after reading the before / after report; no migration, seed or default turns it on.
- **DEC-318 (proposed):** The back-test's "same nights at the suggested rates" figure is a comparison of rule sets on sold nights, never a revenue forecast.
- **DEC-319 (unused).**

## 13. Line endings

`git diff --stat 8e3e957b HEAD` equals the same with `--ignore-cr-at-eol` (checked at the final head; see the summary message).

## Fix round 1 (answers to `sf3-yieldtest-AUDIT.md`, audit head `50d4c837`)

1. **Same-night view first; plain warning at the top.** The owner page now shows the same-night view first and the 7-days-ahead view second, both for the **fictional FY26 fixture** (labelled "Demonstration"), and starts with: "Example rules, not this hotel's own rules. The rupee differences are not money the hotel would have earned … Re-run with the hotel's own rules before turning the switch on." The page says the 7-day view overstates the effect (no booking dates in the old software). Both report files (`yield-backtest-2026-12-19.md`, `-lead0.md`) open with a "Read this first" block with the same sentences and name which view they are; the `-lead0` file is the one to read first.
2. **"No rate ever fell" reworded** in this file (section 2, first bullet), in both reports and on the page: a fall is impossible in this back-test; every rise is a night history called busy that sold under 40 %.
3. **Legacy aggregates are out of the app.** `03 Prototype/src/fixtures/ext/yield-backtest-summary.ts` now holds only the fictional FY26 fixture rows (both views); the ten legacy years exist only in the two reports under `05 Delivery Evidence\SF3\`, and the page says the old-years back-test is a separate document. `tools/yield-backtest.mjs --write-fixture` writes only the fixture. New test `[SF3-YT] no figure of the legacy back-test is in the app`: it reads the ten legacy revenue totals from the committed report CSV and fails if any is found in any source file or in the built page (`dist/index.html`, `Hotel Control Centre.html` when built). Mutation: a legacy total appended to the fixture file → test fails. Note: the earlier commits in the branch history still contain the old fixture; the merge should squash or the history be left (the figures were never on `main`).
4. **Floor test added** (`on the books still set the minimum`: 18 of 23 booked after the as-of date, curve alone below 18 → 78 % and ₹2,200). Mutation `sold = f.rooms` → the test fails (before this round the same mutation left all tests green).
5. **Speed.** The stays and per-night counts are built once per state object (WeakMap; a state is never mutated) and passed to `fcForecastNight`; results identical (parity, golden and OFF-hash tests unchanged and green). Timing for `yldCalendar` 30 nights, FY26 fixture, Node: OFF 15 ms; ON **before 555 ms → after 36 ms** (first call, includes building the context), 22 ms on the next call. Budget test: first calendar < 300 ms, repeat < 150 ms, results identical across calls. Server note: `SqlYieldRealCurve` still reloads the reservation history on every `LoadInputsAsync` while the switch is ON (calendar, each quote, each measurement report); a per-business-date cache is a follow-up, not built here.
6. **`Hcc.Configuration.Tests` `FeatureGateHttpTests.Gated_command_routes…`:** two entries, `DismissCustomerMergePair` and (found on the re-run) `ReverseCustomerMergeDismissal`, added to the pinned CRM list in that test file (test file only; both routes belong to stage A lane A3). That test now passes; `Concurrent_changes…` still fails in this run (46/47), as before: timing-sensitive, left alone. The timing-sensitive `Concurrent_changes…` test was left alone.
Audit notes taken in the same round: note 6 (integer percentage rounding `round(sold*100/sellable)` in the new prototype code, matching the server) done. Note 12: the page has a wide table on the phone (10 columns, not cards); not checked on a phone, left to the stage-D screens pass. Notes 7, 8, 9, 10 stay as disclosed (no same-bookings twin fixture for the curve percentage, the page's next-30 table is the prototype's computation, no server endpoint, separate-connection read).
