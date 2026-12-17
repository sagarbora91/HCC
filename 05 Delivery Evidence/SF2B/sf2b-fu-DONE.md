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

## Audit fixes (Opus audit PASS WITH NOTES, `sf2b-fu-AUDIT.md`; commits 81678a58 and the one after it)
Fixed, each with a test:
1. **Phone give-back of a capped room.** `mfRoutingPlan`: the give-back of `room` from a capped folio ALWAYS carries `capPerNight:null`; the `cap` argument is now only the cap of the folio that holds the room afterwards. `BillRouting.tsx`: the field shows only when the new room payer is a company; when a capped room is given to another payer one line says "The cap of Rs N a night on <X> ends with this change."; the old `capSend` null hack is gone. Tests (real handlers): `phone plan: a capped room moves to another payer in ONE save` (X capped -> Y with a new cap; X -> Y with none; X -> guest via the changed give-back test, both `cap` arguments, no cap left on any folio; the raw `SF_ROUTE_SET` without the clear still refuses `SF_CAP_NEEDS_ROOM`). **Before the fix** (routing.ts restored to HEAD): 2 of 69 FAIL ("the give-back carries capPerNight:null", "X give-back clears the old cap"); after: pass. The existing test "giving the room back to the guest..." was changed on purpose: it used to assert the refusal for a plan built without the clear, which is exactly the bug.
2. **Desktop hidden field.** `Split.tsx` now sends `sfCapToSend(capShown, cp.send)` (new helper in `SplitLogic.ts`), so a value typed before Room was unticked is not sent. Test: `sfCapToSend ...` (helper plus the `sfCapRowShown` cases). The inline condition lives in JSX that the static-markup harness cannot click, so this test pins the helper; it could not "fail before" (the helper is new).
3. **Room-move test.** ADR is now computed on the MOVED capped stay against a control moved the same way (3,000, equal), `isLiveNight` also checked right after the move; dead line removed. A reader that double-counts only after a MOVE would now fail; not demonstrated by a mutation (none exists in the code).
Notes: 4 `StayChangeCapTests` asserts `INVALID_TRANSITION` and the text "outside the stay" for the released night; 5 `Sf2bCapReadersTests` also pins the day's room revenue (Rs 6,000) next to ADR 3,000: the report has no charged-night cell, so the count (2 nights) is only derivable from those two numbers, said in a comment; 7 `.capfld-wide` removed, `--c-9a3b2a` replaced by `--danger-text`, `probe.png` was already deleted in bfc14cf2, the commit "WIP from earlier run" is NOT squashed or rewritten (pushed history kept); 8 SF-CONTRACT row separator "; " added (the `SF_FOLIO_OPEN` row pointer was NOT added: it was not cheap to word without a redesign of the table row; the SF_ROUTE_SET row already says `capPerNight` is also on `SF_FOLIO_OPEN`); 9 added the very-large-input pin for `sfCapInput`; NOT added: a test of the `MfBillRouting` component state and of the desktop Open-form submit path (the harness renders static markup only).
**Note 6 (deviation, stated plainly):** `Sf2bCapTrialBalanceTests` asserts that the capped stay's trial balance EQUALS the uncapped control's, and checks the payer split on `bill.charge` rows (company folio 3 x (cap + tax), guest folio 3 x (rest + tax)), not on party sub-ledgers. Reason: a charge voucher posts to receivable 1100 whatever the payer; the party appears only on the settlement voucher. So the cap split is not visible in accounting until settlement. The contract asked for the party sub-ledgers to differ by the split; this is a substitute the orchestrator should confirm against the accounting rulebook. The test also uses a `RoomyGuard` stub, which bypasses D7 company exposure (acceptable for this test).
Line endings: `StayChangeCapTests.cs` is an LF file; the two lines I first added with CRLF were normalised to LF. Range stat vs 68f8b9e5 (excluding the evidence folder) equals the `--ignore-cr-at-eol` stat (12 files, 799/22); no whole-file rewrites.
Re-run after the fixes: `tsc` clean; `HCC_TEST_ONLY=sf2b-fu` 69/69; full `npm test` **3584/3584** (3582 + 2 new; 59 `[FIT]`), 0 FAIL (the one-line large-input pin was added after that run and checked with the filtered run, 69/69). Server: Counter 114/114, Integration (`Sf2b|Sf`) 50/50 (run after the C# edits, before the LF normalisation of two lines). Note: my first Counter run failed to compile (missing `using Hcc.Contracts;` for `HccErrorCode`), fixed in the same stage.
Not re-run: the fit tool and the mutation checks (no reader code changed; the layout change is measured in stage 7).
## Stage 7 - fit of the audit-fix states (phone Who-pays card)
Rebuilt the app from the audit-fix head and drove the check-in review of HCC-1049 at 390x844 with `fit-cap-20261217/capfit.mjs` (extended with two states; raw results `capres-auditfix.json`). Setup: room put on company X with a cap of Rs 2,000 and saved, then "Change who pays".
- **Capped room given to another company** (field shown for the new company, plus the line "The cap of Rs 2,000 a night on <X> ends with this change."): text 1.0 and 1.3 PASS.
- **Capped room given to the guest** (hint line only, no field): text 1.0 and 1.3 PASS.
Checks: no sideways overflow, no clipped or hidden action buttons (Back / Check in stay in the sticky footer), touch size (44 / 48 px) met, input text 16 px at 1.0 and 20.8 px at 1.3 (same as every other input, nothing shrunk); the hint wraps to 3 lines at 1.3 and pushes nothing out of reach. As for the earlier phone states, the check-in sheet scrolls vertically by design on the phone (1766 to 2421 px of content in an 844 px sheet; DEC-213's "a task never scrolls" is the desktop layout, the phone uses cards that scroll); the new line adds about 3 lines to a card that already scrolled. Screenshots: `fu/fit-cap-20261217/phone-cap-ends-to-company-text1.png` and `-text1.3.png`, `phone-cap-ends-to-guest-text1.png` and `-text1.3.png`. The hint shows the amount with `money()` (rupee sign), not "Rs".
No layout change was needed, so the `sf2b-fu` tests and `[FIT]` checks were not re-run (last full run: 3584/3584, 59 `[FIT]`).
## Re-check 17 Dec (Opus re-check, PASS WITH NOTES; report copied over `sf2b-fu-AUDIT.md`)
- **R1 fixed:** the cap value AND its error are now worked out only while the cap field is shown (`sfCapPayloadIf(shown, current, text)` in `SplitLogic.ts`, used by `Split.tsx` for the folio edit row and by `BillRouting.tsx` for the phone card). A bad entry left in a field that then hides (Room unticked on desktop; room payer switched to the guest on the phone) no longer disables Save or leaves an error without a field. Test: `[SF2B-FU] sfCapPayloadIf ...` (shown = same as `sfCapPayload`; hidden = nothing sent, no error, for bad values, also on a capped folio; the phone plan with a bad cap typed for Y and the room given to the guest saves). With the helper made to ignore `shown` the test FAILS (69/70), restored it passes (70/70). Limit: the components cannot be clicked in the static-markup harness, so the test pins the helper that both screens now call, not the JSX wiring (same limit as note 9; a small React harness that can change a select is the open item for the next phone-UI lane).
- **R3 recorded:** at 13:38:21 and 13:38:46 two `capfit.mjs phone` runs exited 1 after about 1 s each. Cause: my extension of the throw-away script used `await` inside a non-async arrow (`v!==await room2.inputValue()`), a SyntaxError before anything ran (the first attempt wrote an empty result file, the second showed the error). Fixed and re-run; the phone states were then measured (stage 7). A later run crashed once in the measuring code for the guest state (no input in the cap block) and was fixed too.
- **Open notes (not fixed, none blocks the merge):** **R2** a phone save that fails halfway leaves the old cap cleared (the plan runs command by command; the give-back of X goes first); the message could name the cleared cap, or Y's refusals could be checked first. **R4** no test pins the sync mapping `capPerNight:null` -> `clearNightCap:true` (`money-split.ts:240`); a one-line case in `sync-f8c-split.mjs` would. **R5** this file had mixed line endings; normalised to LF in this edit. Also open: the optional settlement leg of the trial-balance test, and the missing test of the `MfBillRouting` state / desktop Open-form submit.
- **Numbers after R1:** `tsc` clean; `HCC_TEST_ONLY=sf2b-fu` 70/70; full `npm test` **3585/3585** (876 + 909 + 879 + 921), 0 FAIL, 59 `[FIT]` PASS. Server code untouched by this stage, server not re-run.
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
