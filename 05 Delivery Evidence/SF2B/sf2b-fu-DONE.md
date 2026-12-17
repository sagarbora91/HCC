# SF2B lane fu - DONE note (verification run 17 Dec 2026, after the 11:18 power loss)

Branch `claude/sf2b-fu`, contract section 4.7. Code head before this run: 1b82d6bf.

## Stage 1 - look (done)
- Tree at start: clean except untracked evidence under `05 Delivery Evidence/SF2B/fu/`.
- Surviving fit-check reports (pre-crash, whole-app pages, not the cap screens): text 1.3 at 10:54 (128 checks, 0 failing) and text 1 at 11:01 (134 checks, 0 failing, owner + reception). Kept (md + json) under `fit-tool/s1`, `fit-tool/s1.3`.
- The four `probe-*err*` screenshots (laptop-1366 and tablet-landscape, text 1 and 1.3) show a departed-folio dialog of an unrelated guest, no cap field and no visible error: junk, deleted. Per-run `screens-*` folders (git-ignored by the report's own note) and the duplicate `probe.png` deleted.
- No fit error is recorded in either surviving report; the cap screens themselves are re-checked in stage 4.

## Stage 2 - prototype (done, all green)
- `npx tsc --noEmit`: exit 0, no errors.
- `HCC_TEST_ONLY=sf2b-fu npm test`: 67/67 passed (the filter keeps the shared preamble tests); all 11 `[SF2B-FU]` tests PASS.
- Full `npm test` (4 processes, through the lock): **3582/3582 passed** (876 + 909 + 879 + 918), 0 FAIL = 3571 + 11 new. 59 `[FIT]` checks, all PASS.

## Stage 3 - server (done, all green)
`dotnet build Hcc.slnx -maxcpucount:1`: succeeded, 0 warnings, 0 errors (1 min 8 s). Each project run alone through the lock, `--no-build -maxcpucount:1`:

| Project | Passed | Failed |
|---|---|---|
| Billing | 128 | 0 |
| Invoices | 63 | 0 |
| Stays | 110 | 0 |
| Counter | 114 | 0 |
| Accounting | 324 | 0 |
| Groups | 59 | 0 |
| Reporting | 262 | 0 |
| Meas | 189 | 0 |
| Architecture | 3 | 0 |
| Integration (filter `Sf2b` or `Sf`) | 50 | 0 |

Note: the Integration filter was `FullyQualifiedName~Sf2b|FullyQualifiedName~Sf`; the full server suite was not run (not asked; the gate does that).

## Stage 4 - fit at text 1.0 and 1.3 for the cap screens (done, no fit error, no code change)
`tools/fit-screen-check.mjs` cannot reach these screens (`fit-modals.json` opens a dialog with one click; the cap field needs a company folio chosen and, for the edit row, a saved one). Deviation: a throw-away Playwright script drove the real built app instead (owner, in-house stay HCC-1041 for the desktop; check-in of HCC-1049 for the phone). Script and raw results are kept next to the screenshots: `fit-cap-20261217/capfit.mjs`, `capres.json` (38 PNGs, text 1 and 1.3).
States: Open-folio form (company + room: cap field empty, "2,000" typed, "12.5" bad), saved company folio edit row (cap shown, "0" bad), phone Who-pays card (collapsed, company without cap, "2000" typed, "12.5" bad). Viewports lap-1366, tab-land (1138x640), tab-port (711x1066), phone 390x844. Checks: page-scroll, page-sideways, modal-clipped, modal sideways, hidden action buttons, touch-size (44 px, 48 px primary), anything scrolling inside the dialog.
Result: **38 of 38 states PASS** (no page-scroll, no sideways, no modal-clipped, no hidden-action, no touch-size). The cap input has the same font size as every other input of its dialog (12 px laptop, 16 px tablet and phone at text 1; scaled with the text size at 1.3). Text was not shrunk anywhere.
Dialog scroll (DEC-213): on laptop and tablet-landscape the `sf-split` body (`modal-body`, the sanctioned `[data-fit-scroll]` panel) scrolls both with and without the cap field (823 px with, 773 px without, in a 625 px panel at text 1), so the cap adds about 50 px to a scroll that already existed; the actions stay in view, nothing else scrolls. Tablet-portrait scrolls only the folio-list part when a folio exists. Phone pages scroll naturally by design (DEC-213 is for the desktop layout).
The earlier builder's "err" probe (laptop-1366, tablet-land) was not a cap error: the screenshots showed an unrelated departed folio. No fit error was found on the cap screens.

## Stage 5 - four mutation checks (done: each test fails when its line is broken, passes when restored)
Each mutation was applied by exact text replacement (one match each), the named test run through the lock, the file restored with `git checkout -- <file>`, the test run again. Nothing was committed from a mutation; `git status` / `git diff` empty afterwards.

| # | Mutated line | Test | Mutated | Restored |
|---|---|---|---|---|
| 1 | `MeasDailyReportsA.cs` line 59: `AND c.night_rest_of_charge_id IS NULL` removed | `Sf2bCapReadersTests.SF2B_FU_manager_flash_adr_counts_a_capped_pair_as_one_night` | FAIL (expected 300000, actual 200000: ADR over 6 lines) | PASS 1/1 |
| 2 | `RoomWiseRevenueReport.cs` line 27: same condition removed | `SF2B_FU_room_wise_revenue_counts_three_nights_and_sums_cap_and_rest_lines` | FAIL (expected 3 nights, actual 6) | PASS 1/1 |
| 3 | `SqlCustomerStore.cs` line 80 (`ChargeColumns`): `CASE WHEN c.night_rest_of_charge_id IS NULL THEN 1 ELSE 2 END` replaced by `1` | `SF2B_FU_customer_average_rate_is_per_night_not_per_line` | FAIL (expected 300000, actual 150000: half the rate) | PASS 1/1 |
| 4 | prototype `domain/reports/p2-a/common.ts` `isLiveNight`: `&&!l.nightRestOf` removed | `HCC_TEST_ONLY=sf2b-fu`: `[SF2B-FU] room move ... a pair is one posted date` ("a pair is one live night") and `[SF2B-FU] early departure ...` ("two nights, not four lines") | FAIL (2 of 67) | PASS 67/67 |

Lesson, no code change: my first attempt used a filter that matched nothing (`Name~` on the server, upper-case `HCC_TEST_ONLY` which matches the test FILE name in lower case) and so "passed" with the mutation in place; that was caught by reading the logs and the whole stage was re-run with the corrected filters. Only the second run is reported above.

## Stage 6 - summary

### What was built (head before this run 1b82d6bf, code unchanged by this run)
Cap field "Company pays up to (Rs per night, before GST)" on the desktop Split-bill dialog (open form + company folio edit row + "cap Rs N a night" line) and on the phone Who-pays card; helpers `sfCanSetCap`, `sfCapRowShown`, `sfCapInput`, `sfCapPayload`, `sfCapText`, `sfCapLine`; `mfRoutingPlan(...cap)`; `/* SF2B-FU */` block in `v22-fixes.css`; server `BillingService.cs` refuses an invoiced partner folio with `INVALID_TRANSITION` + reason `SF_FOLIO_INVOICED`; tests: prototype `stream-sf2b-fu.mjs` (11), `StayChangeCapTests` +2, `Sf2bCapReadersTests` (3), `Sf2bCapTrialBalanceTests` (1), `BillCorrectionCapTests` +1 (= +7 server).

### Every check, with numbers
- tsc: clean. Prototype `npm test`: 3582/3582 (3571 + 11), 59 `[FIT]` checks PASS.
- Server build 0 warnings 0 errors. Billing 128, Invoices 63, Stays 110, Counter 114, Accounting 324, Groups 59, Reporting 262, Meas 189, Architecture 3, Integration (Sf2b|Sf) 50: all pass, 0 failed.
- Cap screens fit: 38/38 states pass at text 1.0 and 1.3 (4 viewports).
- Mutation checks: 4/4 fail when broken, pass when restored.
- Line endings: `git diff --stat 68f8b9e5..HEAD` (excluding the evidence folder) equals the `--ignore-cr-at-eol` stat; the largest edits are in the new test files and the three UI files; `BillingService.cs` is 1 line changed (CRLF kept).

### Deviations from the contract
1. Fit check: `tools/fit-screen-check.mjs` cannot reach the cap states (single-click openers only), so a throw-away Playwright script was used (kept in `fit-cap-20261217/`). The tool's own whole-app runs (pre-crash, 11:01 text 1, 10:54 text 1.3) were 0 failing but never covered the cap screens; I did not re-run the whole-app tool.
2. Contract point 1 asks `$env:HCC_TEST_ONLY='\[FIT\]'; npm test` through the lock; the full `npm test` (which includes the 59 `[FIT]` tests) was run instead.
3. The Integration project was run with the filter `Sf2b|Sf` as asked (50 tests); the full server suite was NOT run (that is the gate's job).
4. Prototype acceptance said +8 tests; the file holds 11 (the contract list plus three splits). Server +7 as asked.
5. `02 Planning/agents/SF-CONTRACT.md` shows a one-line change since 68f8b9e5 (from the earlier builder); not touched by this run.

### Open notes
- The `sf-split` dialog body scrolls on laptop / tablet-landscape; it already did without the cap field (773 vs 823 px in a 625 px panel). It is the sanctioned `[data-fit-scroll]` panel, so DEC-213 is met; the owner may want the form shorter, which is a redesign and was not done.
- Evidence screenshots from 13 Dec (`desktop-*`, `phone-*` in `fu/`) predate today's CSS edits; the new set is in `fu/fit-cap-20261217/`.
- Not on `main`; gate of the lane not run.
