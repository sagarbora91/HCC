# Paper bills and complimentary stays · fix round 6 (22 Dec 2026)

Branch `claude/fix6` (cut from `claude/sf3` `c547dada`, pushed). Prototype AND server. Builder: Sonnet session. An Opus audit follows: every judgement call is listed in section 5.
Inputs: the owner's answers of 22 Dec 2026 (DEC-328 / 329 / 330, register rows added), the Opus audit `pap-fix4-AUDIT.md` (F4-1…F4-8, N1, N2) and the server report `srv1-leftovers-FIX.md` (its owner questions 1 and 2 are the owner's DEC-328 and DEC-329; question 3, the round-off wording, is closed by DEC-330: rupees on both sides).

**No migration. No new permission. No wire-contract break** (two optional fields were added: `MoveFolioChargeRequest.CompChoice`, `ApprovalView.CompChoice`).

## 1. Per item: what was wrong, what changed

### DEC-330 · the paper total is a whole rupee amount
- **Was:** the total had to equal the folio total to the paisa and the round-off line was allowed 5 paise per rate slab.
- **Changed:** `03 Prototype/src/domain/streams/paper-invoice.ts` (`PAPER_ROUND_MAX` = 50 paise, `ppTotalAgrees`), `03 Prototype/src/services/mock/handlers/paper-invoice.ts` (`ppBuild`, confirm re-check), `08 Production/src/Hcc.Domain/Invoices/PaperInvoiceRules.cs` (`Assess`, `TotalAgrees`, `RoundMaxPaise`), `08 Production/src/Hcc.Application/Invoices/PaperInvoiceService.cs` (confirm re-check), the hint text on `PaperPage.tsx`.
- **Rule as built (same code, same words on both sides):**
  1. the total typed from the paper must be whole rupees, else refused: "Total on the paper: type a whole number of rupees, rounded to the nearest rupee (for example ₹4,190, not ₹4,190.40)." (`PAPER_ROUNDOFF`);
  2. the round-off line = total − Σ lines' gross amounts must be within 0.50 either way (exactly 0.50 accepted up and down), else "Total on the paper: it must be the lines rounded to the nearest whole rupee. Lines 4,190.40, total 4,191.00: the round-off would be 0.60, at most 0.50 either way." (`PAPER_ROUNDOFF`);
  3. the round-off line as printed on the invoice (taxable + CGST + SGST + round-off = total) is still typed and must be total − parts (`PAPER_ARITH`) and is bounded by the same 0.50 (this keeps DEC-327: GSTR-1 and the reports carry the paper figures and this line as issued);
  4. the paper total agrees with the folio when it is the folio total rounded to a whole rupee: |paper − folio| ≤ 0.50, else `PAPER_TOTAL_MISMATCH` with the figures (this replaces "equal to the paisa"). The slab variance band (5 paise per slab and component, Owner decides above it) is **unchanged**: only the round-off line stopped being counted per slab.
  Paper invoices already entered are not re-validated (a Pending one is re-checked at confirmation with the new tolerance, which can only be looser than before).
- **Worked example (folio ₹4,190.40, 5 % slab):** total ₹4,190 → accepted, round-off line −0.40; total ₹4,191 → refused (round-off would be 0.60, over 0.50); total ₹4,190.40 → refused (not a whole rupee, the message suggests ₹4,190). With a folio of ₹4,190.50 both ₹4,190 and ₹4,191 are accepted.
- **No "paise" in any user-visible text** (prototype and server; asserted in tests).

### DEC-329 · a rate change on a complimentary stay keeps the nights free
- **Was:** prototype and server did not touch a posted free night (prototype: `strPlan` filtered `amount > 0`; server `RepostPlan` the same) so the memo kept the OLD rate; a night that was open but not yet posted was priced at the new rate when it posted (this one is correct: the posting helper takes the record in force). The srv1 report feared "re-posted at the new rate" — in the code as found the free nights were skipped, which also left a wrong memo.
- **Changed:** prototype `stay-rate.ts` (domain plan includes a posted free night covered by an in-force record) and `handlers/stay-rate.ts` (`strApply` re-posts it at Rs 0.00, no GST, memo = new rate, on the folio that held it); server `StayRateRules.RepostPlan` / `StayRoomNight.Free`, `StayRateCommands.ApplyAsync` (+ optional `ComplimentaryNightPosting`) and `ComplimentaryNightPosting.PostAsync(onFolio)`. Nights not covered by a record are re-posted at the new rate as before; closed / invoiced nights are untouched (the plan already skipped them).
- **Example:** free stay at ₹3,000, rate changed to ₹4,000 tonight and later: before, memo ₹3,000 (old rate, not updated); after, the open free nights are re-posted at ₹0.00 with memo ₹4,000, stay total still ₹0.00, one live memo row per night (the reversed line's memo row stays, append-only).

### DEC-328 · moving a free night to a company folio: "Keep the night free" or "Charge the company"
- **Changed (prototype):** `handlers/folio-split.ts` (`sfMoveCheck` asks for `compChoice` when a free night goes to a COMPANY folio, refuses `charge` anywhere else — `SF_MOVE_COMP_CHOICE`; `sfMoveRun` posts the charged night; the request / approval carries the choice and the amount), `handlers/folio.ts` (the approval executes with the stored choice), `features/folio/SplitMove.tsx` (radio group, nothing selected by default, the button waits), `features/folio/modals.tsx` (approval row shows the choice), `clients/sync/money-split.ts` + `money/wire.ts`.
- **Changed (server):** `MoveFolioChargeRequest.CompChoice`, `SplitFolioRules.CompChoiceFor`, `FolioChargeMoveService` (plan, apply, approval amount, audit), `ISplitFolioStore.MemosOfAsync` / `InsertMoveRequestAsync(…, compChoice)` / `MoveRequestAsync` (the choice is stored as a word in the existing `bill.charge_move_request.also_charge_ids` list: **no migration**), `ApprovalView.CompChoice`.
- **Rule as built:** Keep free = today's behaviour (Rs 0.00 line, memo follows, counted once as complimentary). Charge the company = the free line is reversed and the night is posted on the company folio at the memo value with GST at the room slab of that night (`gstForRoomNight` / `IGstRateResolver.RoomNightAsync` on the memo as the nightly rate) and NO memo; from then on the night is a normal sold night for revenue, GST, reports, MEAS and digest, exactly once (the reversed line's memo row stays but is skipped by every reader). A move to a guest or Udhaar folio: free only, no question. The move's existing Manager / Owner approval (or the requester's own same-step approval) covers the choice; the audit line and the approval say which was chosen and the amount.
- **Worked example:** golden-style night at ₹3,000.00 (memo ₹3,000.00). *Keep free:* folio B (company) shows ₹0.00, GST ₹0.00, stay total ₹0.00. *Charge:* folio A line reversed (₹0.00), folio B gets "Room night · 2026-10-24" ₹3,000.00 + 5 % GST ₹150.00 = ₹3,150.00 (CGST ₹75.00, SGST ₹75.00), no memo; stay total ₹3,150.00; complimentary nights −1, sold nights +1.
- **Defaults taken by the orchestrator (owner to confirm):** the charge is the memo value, not typed; on a kept-free night the company's printed folio / invoice shows the Rs 0.00 line without the memo value (nothing printed shows a memo today: the memo is on the staff folio screen only, so no change was needed); the company-credit limit treats a charged night like any night posting, never refused (the server skips its after-move company-limit guard when the move is a charge; the prototype move path has no such guard).

## 2. Audit items

| Item | Done |
|---|---|
| F4-1 | `PaperCheckout.tsx` `paperCheckoutOffered` = open outage AND `ppInOutage(s, outage, business date)` (the handler's `needOutage` window); a Restored outage after its restoration day does not offer the box. |
| F4-2 | The server list returned `paper_date`, which is NULL for a Needed row. `SqlPaperReentryStore.StaysAsync` now returns `COALESCE(paper_date, needed_date)`; the page starts the entry date at `paperEntryDate(s, booking)` = own field, else the server row, else the planned departure. |
| F4-4 | A blank "GST %" is NaN → sent as −1 → refused "Line n, GST %"; only 0, 5, 12, 18, 28 are accepted, on both sides (new words: "type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5)."). The test that asserted blank = 0 was changed. |
| F4-5 | One `checkoutCommand` / `checkoutExtras` builds the CHECKOUT of both dialogs: key `checkout:<id>:ota:paper` when both boxes are ticked. |
| F4-6 | The prototype CC-03 report lists the shift sheets (type "Shift", number `PSH-n`); the page log, the report and the server show the same number (the prototype's own id is already `PSH-<n>`; the n differs between the mock and a server, as every id does). |
| F4-7 | Tests added (section 3): entry date, tick box on a Restored outage, phone key, a state-to-command test (`checkoutCommand` with box states) in place of a source regex for the command; the two dialogs are checked to call it. No rendered click test: the repository has no DOM test library. |
| F4-8 | The series header and the number examples take the financial year of the open outage's start (`useSeries`). |
| N2 | **Real.** `paperFromServer` dropped the server's `gaps` and `blockers`; `ppOutageBlockers` / `ppGapList` then counted bookings that carry no paper documents in server mode, so the close totals read "HCC 0 for ₹0" on every day. Fixed contained: the outage keeps `serverGaps` / `serverBlockers` (split into hard items and FO-23 differences by the text shape) and the two functions return them when present; the mock is unchanged. Not checked against a running server screen. |
| N1 | **Not changed. Owner question, restated:** `paperNeeded` is accepted when no outage has ever been recorded (mock `needOutage` and server `PaperOutageGuard`: the guard applies "once one is on record"). The screens never offer the box then, but an API caller with `checkout` can check a stay out with no invoice number; the day close still blocks it until a paper invoice is entered. Should check-out on paper be refused until an outage is on record, or does a hotel that has never recorded an outage still need it? |

## 3. Tests added or changed

### Added
- **Prototype** `03 Prototype/tests/sync-zz-pap-fix6.mjs` (sorts last; 21 tests, names `[FIX6]`): DEC-330 (5: round down accepted with round-off −0.40; paise and wrong-way refusals in rupees, no "paise"; exactly 0.50 up and down; typed round-off and the confirm re-check; whole-rupee folio), F4-4 (1), F4-1 (1: open, restoration day, the next day, the handler agrees), F4-5 / F4-7 (1: `checkoutCommand` for every box state, both dialogs call it), F4-2 (1), F4-6 (1: shift row in the CC-03 report, same number as the page log), F4-8 (1), N2 (1), DEC-329 (3: free night re-posted free with the new memo and counted once, a night not covered is re-posted at the new rate, a moved free night stays on its folio), DEC-328 (6: choice asked and refused when missing, keep free, charge with the worked amounts, guest folio / stray "charge" / ordinary charge, request → approval carries choice and amount → Manager approves, the dialog default is none and the button waits).
- **Server**: `Hcc.Invoices.Tests/Domain/Fix6PaperRulesTests.cs` (6: DEC-330 accept / refuse / exactly 0.50 / typed round-off / folio tolerance, F4-4), `PaperReentrySqlTests.F4_2_…` (a Needed row carries the day recorded at check-out), `Hcc.Integration.Tests/Sf3CompStayTests.cs` (3 over HTTP with the real composition: DEC-329; DEC-328 charge incl. the refusals, the free line reversed, no live memo row, room money = memo, audit text; DEC-328 keep free + the Reception request → approval with `CompChoice` and amount → Owner decides).
### Changed (they asserted the old rule)
- `stream-pap-lanes12.mjs` (2 tests: the golden refusals and the figures test: a 14-paise round-off is now a slab variance for the Owner, a total with paise is `PAPER_ROUNDOFF`, the mismatch case uses consistent lines of another total), `sync-zz-pap-fix4.mjs` (3: blank GST % is NaN not 0 and the new rate words, the check-out command goes through `checkoutCommand`, the CC-03 report no longer hides the shift sheets).
- Server: `PaperRupeeMessagesTests` (rate words, round-off text), `PaperInvoiceRulesTests` (golden refusals), `PaperInvoiceSqlTests` (2 tests, same reasons).
- The golden parity case `pap-golden.json` is unchanged and still passes on both sides (gross = total 7,510.00, parts 7,509.98, round-off 0.02).

### Results (through `tools/Invoke-Serialized.ps1`, label fix6, committed and pushed before each long run)
| Check | Result |
|---|---|
| `npx tsc --noEmit` | clean |
| `npm run build` | built (5,272 KB) |
| `npm test` (4 processes) | **3885 / 3885** passed (898 + 1019 + 973 + 995 in four processes; 21 of them are new in this round). Re-run on the final head after the last CSS / dialog edit. |
| `node tools/themes.mjs --check` | themes.css up to date |
| `node tools/rpt-catalogue.mjs --check` | catalogue up to date (128 reports) |
| `dotnet build Hcc.slnx -warnaserror` | 0 warnings, 0 errors |
| `node tools/migrations-lock.mjs` | in step (263 migrations), none added |
| `Hcc.Invoices.Tests` | **137 passed**, 0 failed |
| `Hcc.Billing.Tests` | **181 passed**, 0 failed |
| `Hcc.Stays.Tests` | **116 passed**, 0 failed |
| `Hcc.Reporting.Tests` | **267 passed**, 0 failed |
| `Hcc.Integration.Tests` filtered (Sf3CompStay, F8Tests2Split, Sf2b*, F8dSplitMoney, Paper*, SfGolden) | **67 passed**, 0 failed (includes the 3 new) |
| `Hcc.Accounting.Tests` filtered (Sf3Move trial balance, StayComplimentary ledger) | 2 passed |
| `Hcc.Groups.Tests` filtered (GroupSplitFolio) | 8 passed |

Honest notes on the process: for the prototype the first full run of the new test file had 12 of 21 red for real reasons (the round-off limit was typed in the wrong unit, 5000 instead of 50 paise; `isCompNight` was read after the reversal line was pushed; test set-up order). The server charge test was red once (a second GST snapshot for the charged line, 409 `NOT_AVAILABLE`). The tests were written together with the code, **not** run first against the unchanged code (a fail-first run against the base was not done: the new test files import helpers that do not exist there).

## 4. Migrations
None. Lock in step (263 migrations, highest 5016). The DEC-328 choice rides in `bill.charge_move_request.also_charge_ids` (append-only, `varchar(400)`) as the word `free` or `charge`.

## 5. Judgement calls and defaults for the owner to confirm (and for the Opus audit)
1. **DEC-330, which "lines"?** The old model had the lines' gross including the round-off (gross = total). The owner's rule defines the round-off as total − Σ gross; the printed invoice equation is taxable + CGST + SGST + round-off = total. I check both: |total − Σgross| ≤ 0.50 and typed round-off = total − Σ(taxable+CGST+SGST) with |round-off| ≤ 0.50. The golden paper case (gross = total 7,510.00, parts 7,509.98, round-off 0.02) passes unchanged. The stored round-off line (what GSTR-1 reads) is the second one.
2. **Folio comparison:** a paper bill is accepted when its total is within 0.50 of the folio total (rounded to the rupee); the slab figures are still compared to HCC's with the 5-paise band (an Owner decision above it), so a wrong tax split is still caught.
3. **Strict parts = gross is not demanded:** the paper's own tax rounding (taxable + CGST + SGST vs the line's gross) is absorbed by the typed round-off line within 0.50, as before.
4. **DEC-329 on a moved night:** a free night kept free on the company folio stays there when the rate changes (the re-post uses the night's own folio); a capped night is never a free night.
5. **DEC-329 scope on the server:** a re-post also happens when only the guest count changes (as before), so a free night's memo is re-written with the unchanged rate then.
6. **DEC-328 charge:** GST slab = the room slab of that night at the memo rate (so a memo above ₹7,500 is charged at 18 %, below at 5 %), "no memo on the new line"; the new line's label drops " · Complimentary".
7. **DEC-328 choice storage:** a word in the existing request list instead of a new column (to avoid a migration); the SQL adapter parses it. The approval shows the choice on the wire as `compChoice` (new optional field).
8. **DEC-328 desktop and phone use the same dialog** (`sf-move`), so one component carries the choice; checked at 360 px (section 6).
9. **N2 split of blockers by text shape:** the server returns one list; FO-23 differences are recognised by their wording ("<date>: paper invoices … / paper collections …"). A wording change on the server must keep that shape (a test pins it).
10. The orchestrator's three defaults of DEC-328 (above).

## 6. Browser checks
A scratch page (outside the repository, since deleted) rendered the real `SfMoveModal` and `PaperPage` with the app's CSS bundle and the mock handlers, in the built-in browser.
- **DEC-328 dialog, desktop (1024):** choosing the company folio shows "This night is complimentary. What does the company folio get?" with "Keep the night free" and "Charge the company · ₹3,000 plus GST…", nothing selected, "Move charge" disabled with the hint "Choose whether the night stays free or the company is charged." After "Charge the company" the note explains the reversal and the amount; the move then went through ("Charge moved to folio B").
- **DEC-328 dialog, 360 px (phone sheet class):** first look showed the radios drawn as tiny bullets; fixed with `.sf-comp-choice` rules in `folio.css` (24 px radio + 12 px margin = 48 px target, text wraps). Measured after the fix: rows 297 × 101 and 297 × 126 px, none checked, button disabled, `scrollWidth` 360 = `innerWidth` 360 (no sideways scroll).
- **Paper total, 360 px and desktop:** blank GST % → "Line 1, GST %: type one of the GST rates: 0, 5, 12, 18 or 28 (for example 5)."; total 2121.40 → "Total on the paper: type a whole number of rupees, rounded to the nearest rupee (for example ₹2,121, not ₹2,121.40)." (both widths); total 2122 with round-off 0.60 → "…Lines ₹2,121.40, total ₹2,122: the round-off would be ₹0.60, at most 0.50 either way."; total 2121 with round-off −0.40 → "Paper invoice entered". No horizontal scroll at 360 px.

## 7. Not fixed or not checked
- No test was run against the unchanged code first (see section 3); the DEC-329 and DEC-328 server tests were never run against the base.
- The browser checks used a scratch harness (the real components, the real CSS, the mock handlers), not the full app shell, an emulator, an APK or a production (server-mode) build. In the harness at desktop height the paper entry form is squeezed by the pane height (it relies on the app shell's page frame); I did not judge that layout.
- N2 was fixed from reading and from a test over `paperFromServer`; it was **not** checked against a running server or the production page.
- The phone check-out: no rendered click test (no DOM test library in the repository); the state-to-command function and the call sites are tested.
- DEC-328 on the server: a move of a free night to a guest folio (free, no choice) is covered by the rule and by the prototype tests but has no HTTP test; the "charge" refusal to a guest folio has one. The printed company folio / tax invoice of a kept-free night was checked by reading (nothing printed carries the memo), not by printing one. Reports for a charged night (revenue by line, GST, MEAS, digest) are covered by the readers' own rule (live memo rows only) and the trial-balance test; no new golden was written.
- Day close, GSTR-1 and the night audit for a charged night were not traced beyond the tests listed.
- DEC-329: a server re-post for a guest-count-only change also rewrites a free night's memo (unchanged rate); harmless but not asked for.
- Not done: no APK, no gate, no merge, no change to `04 Android`, nothing pushed to `main`, N1 left to the owner. The knowledge graph and HANDOFF were not updated (the orchestrator does that after the audit).
