# SF3 fix11b: the study reports keep the paper round-off apart (branch `claude/fix11b`, from `3f0ff5e8`, 25 December 2026)

Owner approval of 25 Dec 2026: the study reports no longer count a paper bill's round-off (DEC-332) as "Other revenue". App and server alike. No migration; no new decision (the outcome is a dated sentence in the DEC-332 row).

## What changed
- The one study input per bill has a new part, `roundOffPaise` / `RoundOffPaise`, taken out of "other". The billed total is unchanged.
- The line is found by its stored mark (`Line.roundOff`; server `bill.charge_round_off`, 4991), never by its words. A reversal of a marked line counts as round-off.
- App: `domain/analytics` (`legacy-input.ts` `roundOffLineIds`, `beyond-lib.ts`, `legacy-core.ts`, `legacy-revenue.ts`, `beyond-finance.ts`, `types.ts`). Server: `Hcc.Reporting/Analytics` (`SqlAnalyticsInputSource.cs`, `LegacyCore.cs`, `LegacyRevenue.cs`, `BeyondFinance.cs`). Report catalogue regenerated (`tools/rpt-catalogue.mjs`).
- Imported legacy history has no such line, so it shows 0. The column and rows are always there, as the SF3-A2 halls columns are: the report columns are a fixed set.
- Net billed, net revenue, taxable value and the revenue ratios leave the round-off out. Net billed + GST + Round-off = Total billed.

## Every study report

| Report (`rpt.study.*`) | Before (round-off inside "other") | After |
|---|---|---|
| revenue-monthly | Other and Net billed counted it | "Round-off" column in Monthly and FY summary; Other and Net billed leave it out. FY x Month grid and charts (total billed) unchanged |
| year-comparison | "Revenue head mix" Other % counted it | shares of room + F&B + other now leave it out (Room, F&B, Discount % move too). No column: it is a share table, not a split of the total. Totals unchanged |
| index-vs-base | billed totals only | unchanged |
| fy-deep-dive | in "Non-room net change" | new step "Round-off change" in the price-volume bridge; non-room change leaves it out; the bridge still adds to the billed total. Other blocks use room revenue or total billed |
| occupancy-history | no money split | unchanged |
| operations-patterns | no money split | unchanged |
| rooms-and-rates | "Discount % of gross" counted it in gross | gross leaves it out |
| zero-rate-complimentary | room charge and received | unchanged |
| receivables-bad-debt | dues from billed less paid | unchanged |
| revenue-kpi | room revenue only | unchanged |
| channel-economics | room revenue only | unchanged |
| pricing-shape | "Discount % of gross" counted it in gross | gross leaves it out |
| guest-repeat-value | Net billed (one figure) counted it | Net billed and per guest leave it out; no column, the table has no split |
| guest-origin-plan | no money | unchanged |
| housekeeping-operations | no money | unchanged |
| fnb-halls-ancillary | "Other charges", per bill and % of room counted it | left out; no column, the table has no total to agree with |
| finance-cost | P&L "Other revenue", Net revenue, Gross operating profit; GST taxable value and effective GST % counted it | P&L: line "Round-off (not revenue)" under Net revenue; Net revenue and Gross operating profit leave it out. GST reconciliation: "Round-off" column, taxable + GST + round-off = billed. Cash & bank and the billed chart unchanged |
| corporate-accounts | Net billed, per night, company order, win-back counted it | left out; no column. Unpaid unchanged |
| compliance-risk | counts only | unchanged |
| forecast-scenarios | room revenue only | unchanged |
| owner-dashboard (the only phone report) | billed; discount % of gross | billed unchanged; discount % leaves it out; no new column |
| management-pack | composes the reports above | carries their new column and rows; executive summary reads room lines only |

## Goldens and snapshots (each change checked cell by cell)

| File | Reason |
|---|---|
| `Goldens/study-b-an.json` | finance-cost: the P&L gains one row (amount 0) and GST reconciliation one column (all 0) |
| `MeasStudyA/fy26-parity.json` | revenue-monthly gains the column (all 0); price-volume gains "Round-off change" (0) |
| `MeasStudyA/sf3-a2-parity.json` | revenue-monthly gains the column (all 0) |
| `MeasStudyA/fix11b-parity.json` | new: two years with round-offs, app and server compared cell by cell |
| `rpt-golden/goldens/rpt.study.revenue-monthly`, `.finance-cost`, `.management-pack` | the same column and row, zeros |
| `catalogue.json` (both copies) | new column `roundOff` of revenue-monthly |

No existing figure changed in any golden. No existing test was weakened or skipped.

## Tests
- New, app: `tests/stream-fix11b-roundoff.mjs` (rounded up, rounded down, reversed, a typed charge with the same words; both app loaders; rows and columns add up). With the fix removed, all 4 fail.
- New, server: `AnalyticsInputSqlTests.FIX11B_...` (the same four stays, same figures as the app) and `StudyParityTests.The_round_off_part_...`. They use the new field, so they cannot compile against the old code.
- Exports: the screen = Excel = print test passes for every study report. Printed revenue-monthly and finance-cost tables measure 1047 px wide in a 1047 px A4 landscape body, before and after; no text size changed. Phone: only the Owner dashboard shows on the phone, and it has no new column.

## Checks
- `npx tsc --noEmit` clean; `npm run build` done; report catalogue current (128 reports).
- Prototype: touched and near test files (fix11b, meas, sf3, sf2b, sf-golden, golden, f7, f8, rpt, study, leftovers2, fit): 1125/1125.
- `dotnet build Hcc.slnx -warnaserror`: 0 warnings.
- Server: `Hcc.Reporting.Tests` 269/269; `Hcc.Meas.Tests` 236/236; `Hcc.Integration.Tests` study-input classes (SF golden, SF2B cap, SF3 comp stay) 16/16; `Hcc.Billing.Tests` complimentary readers 23/23.

## Not run / not checked
- Full gate, full `npm test`, the other server projects.
- No emulator or device run.
- The server PDF was not rendered and looked at. It gives every column an equal share of an A4 landscape page, so revenue-monthly goes from 14 to 15 columns of about 52 pt each.

## Questions
None open. One choice to note: the P&L's Gross operating profit no longer includes the round-off (it is not revenue). The ledger for it is still the open CA point of DEC-332.
