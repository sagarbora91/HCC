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
| finance-cost | P&L "Other revenue", Net revenue, Gross operating profit; GST taxable value and effective GST % counted it | P&L: line "Round-off (not revenue)" below Gross operating profit; Net revenue and Gross operating profit leave it out. GST reconciliation: "Round-off" column, taxable + GST + round-off = billed. Cash & bank and the billed chart unchanged |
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
- The server PDF was not rendered in this first round (see Audit fixes).

## Questions
None open. One choice to note: the P&L's Gross operating profit no longer includes the round-off (it is not revenue). The ledger for it is still the open CA point of DEC-332.

## Audit fixes (Opus audit of `cab03104`, 25 December 2026)

All five findings were checked and are right. Commits `d6e7d63e` (studies) and `3176f60c` (server PDF).

1. **Server PDF, money over money.** Cause: equal columns, 7 pt, no wrap or fit. Now a table whose headers and values all fit keeps equal columns as before. Otherwise widths follow the content, headers and long texts wrap, the widest columns give way first, and a table too wide even then continues in a second block that repeats its first column. A number or date is never broken; text size is unchanged; a row that would fall off the page starts a new one. Writer widths are now the Helvetica metrics (they were an average), so right-aligned text in every PDF sits exactly on its column edge. A wrapped cell is one PDF text object, so it reads back whole. Files: `Renderers.cs`, new `PdfColumns.cs`, `MinimalPdfWriter.cs`. A rendered revenue-monthly PDF with lakh amounts and paise was looked at: one landscape page, nothing overlaps, header collisions gone.
2. **Moved discount counted three times** (`beyond-lib.ts`): discounts are now summed signed.
3. **Reversals left in "Other"**: both app loaders file a reversal under the kind of the line it reverses (`partOfLine`), as the server does. A credit-note line that names its charge (`adjusts`) follows it too, which is also what the server does with credit-note lines. A credit note that names nothing stays in "Other". `buildAnInput` also no longer gives a negative zero discount.
4. **P&L**: "Round-off (not revenue)" is now below Gross operating profit, app and server.
5. **Tests**: new assertions for year-comparison head mix, rooms-and-rates (unpaid ageing left out, since money still due carries the round-off), pricing-shape, guest-repeat-value and owner-dashboard. `fix11b-parity.json` is now compared, and written only with `FIX11B_WRITE=1`.

**Goldens changed, row order only** (same rows and values, checked by script): `rpt.study.finance-cost`, `rpt.study.management-pack`, `Goldens/study-b-an.json`, `MeasStudyA/fix11b-parity.json`. No golden value changed because of findings 2 or 3: no demo data has a moved discount or a re-posted night.

**New tests and proof:** app, `stream-fix11b-roundoff.mjs` (moved discount, reversed and re-posted night, reversed food, credit note that names its charge; fails with the old loaders); server, `AnalyticsInputSqlTests.FIX11B_a_moved_discount...` (same stays; the server already gave these figures); `PdfColumnsTests` (no overlap with real widths, lakh amounts with paise; 4 of its 5 fail with the old `Renderers.cs`, the fifth checks that a fitting table is unchanged).

**Checks after the audit fixes:** `tsc` clean; `npm run build` done; catalogue current; near app tests 1,125 of 1,127 with only the two row-order goldens failing, then meas, golden, rpt and fix11b 541 of 541 on the regenerated ones; `dotnet build Hcc.slnx -warnaserror` 0 warnings; `Hcc.Reporting.Tests` 274/274, `Hcc.Meas.Tests` 236 + 1 = 237/237, analytics Integration classes 16/16. Not run: full gate, full `npm test`, other server projects, emulator or device. Only the revenue-monthly PDF was looked at; other PDF reports are covered by the existing tests and by the rule that a fitting table keeps its old layout.

## Re-check fixes (Opus re-check of `6f1fde9d`, 25 December 2026)

All three findings were right (read in the code; the new tests reproduce them on the previous code).

1. **Line break in a short cell** printed over the next row. Every PDF text (cells, numbers, headers, titles, page header and footer) is now put on one line first; only the renderer's own wrapping makes new lines.
2. **Nearly empty pages.** While every row is one line and every table one block, pages and positions are the print model's, as before. From the first table that wraps or continues in a second block, rows flow and a page ends where the paper does. Column widths and blocks are worked out once from the whole table (`PrintTable.Continued` marks the model's cut pieces).
3. A row with no columns no longer throws; a title moves to the next page with its header and first row; a chart table in two blocks draws its chart once.

**Tests** (`PdfColumnsTests`): line break as CRLF, LF and CR; 100 two-line rows in landscape (no nearly empty page, each row once and in order, same header and widths on every page); a 100-row table that fitted keeps the model's pages; no columns and title placement; chart once. On the previous code the line-break, long-table, no-column and chart tests fail (6 cases); the fitted-table test passes there, as it should. Rooms-and-rates and zero-rate, rendered from the FY26 parity data, were looked at.

## Known limits (left on purpose)

- A credit note that names no charge stays in "Other".
- A single row taller than a page is not split across pages.
- `pdf-drift.mjs` (named in a comment of `MinimalPdfWriter.cs` as the Node twin of `PdfText.Extract`) has not been changed for wrapped text.
- A very long table title is not wrapped (seen on zero-rate, portrait: it reaches into the right margin). Chart series titles print with their `bar|` / `line|` prefix in the render from parity data. Both are older than this branch.

**Checks:** `dotnet build Hcc.slnx -warnaserror` 0 warnings; `Hcc.Reporting.Tests` 281/281; `Hcc.Meas.Tests` 237/237. Integration classes and app checks were not re-run: this round changes only the server PDF renderer and its tests.
