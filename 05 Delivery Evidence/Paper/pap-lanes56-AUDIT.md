# Paper bills re-entry, lanes 5-6 and the lanes 3-4 re-check fixes: Opus audit

Branch `claude/mre`, range `4773cac7..523e2601`: `1ca91b02` (the lanes 3-4 re-check fixes) and `523e2601` (lanes 5-6). I read the diffs with `git diff --ignore-cr-at-eol`. Inputs: `pap-lanes56-DONE.md`, my `pap-lanes34-AUDIT-2.md`, and design `HCC_Paper_Bills_Reentry_Design_v1.md`.
This audit is read only. I changed no code and **ran no test, build or screen**: every result below comes from reading the code, and the builder's test results are quoted, not re-run. Fictional data only.

## Verdict: FIX

There are two must-fix items. Neither is visible in the builder's tests: their R1 test types a first number for the second outage, and no test drives the paper-shift form with a paid-out.
- **M1:** the gap list of an outage takes in every paper number ever cancelled. This blocks the outage close for ever.
- **M2:** the Paper re-entry page cannot enter paid-outs, and since the S3 fix a paper shift with paid-outs books a false "cash short" in the ledger.

Everything else is should-fix or a note.

## Part 1: the re-check points

| Point | State | Evidence |
|---|---|---|
| **R1** second outage on the restoration day | **PARTLY**: the split itself is right, but cancelled numbers are not scoped (M1) | **Start rule:** server `PaperReentryService.cs:63-67` and prototype `handlers/paper-invoice.ts:237-241` both refuse an earlier day, a missing time, or a time before the restored time. **The split:** server `OutageScope` + `ScopeSql` (`SqlPaperReentryStore.cs`) and prototype `ppOwns` both cut a shared day at the second outage's `declaredAt`. A document with no entry time stays with the earlier outage on both sides (server `COALESCE(entered_utc,'1753-01-01')`, prototype `t!==''`). **Neither or both:** a document entered after the first outage was closed and before the second was declared is refused `PAPER_NOT_OUTAGE` (no outage is not closed). Everything entered before the second declaration belongs to the first, everything after it to the second. So invoices and receipts never fall into neither or both. FO-23 counts, the no-shift blocker and the server log are scoped. **Not scoped:** cancelled numbers. The gap list on both sides and the prototype CC-03 log take every cancellation before the next outage, with no lower bound (M1, S7). |
| **R2** CheckoutStay {PaperBill} door | **CLOSED** | `S1b_…`: refused, the stay stays InHouse, no paper row is written. |
| **R3** stay-total warning | **CLOSED** | `CashOnFolioAsync` (shift cash + paper cash, all dates) or the day total ≥ Rs 2,00,000 warns. Test `R4b_…`. |
| **R4** S3 / S4 tested through to the books | **CLOSED** | `R4_…`: the projector books the difference once, on the paper date, and a second run books nothing; `is_cash` is asserted; a live Rs 1,000 receipt is refused after Rs 1,99,000 of paper cash. |
| **R5** exact refusal on release | **CLOSED** | `S5_…` asserts `INVALID_TRANSITION` and the GSTIN text. The issue step has no reason code, which is acceptable. |
| **N1** real day close over two days | **CLOSED** | `N1_the_real_day_close_runs_over_a_two_day_outage` runs `w.H.CloseAsync` for day 1 (with a confirmed paper invoice) and for day 2; both return `Completed`. |
| **N2** narration | **CLOSED** | `AccountingEventMapper.cs`: "paper shift 12 (FO-10)" when the id is negative. |
| **N5** paper date passed to the cash check | **CLOSED** | `handlers/paper-invoice.ts`, `accCashGuard(…,date)`. |
| **N6** fixed clock | Left as asked. **Not a real risk:** the test needs the real date to be after 26 Oct 2026, which is permanently true now. |
| **N4** `is_cash` back-fill | Left as asked. **Not a real risk** as long as no database with 5015 rows exists before 5016; none has ever been installed (setups never run, CLAUDE.md). Close it before the first trial install takes this branch, or record that it is not needed. |

## Must-fix

- **M1. The gap list counts every paper number ever cancelled, so a later outage can be blocked from closing for good** (both sides).
  - **Where:**
    - server `SqlPaperReentryStore.UsedNumbersAsync`: `UNION SELECT invoice_no FROM ivc.paper_cancelled WHERE property_id = @p AND cancelled_utc < @next`, with no date or outage bound;
    - prototype `domain/streams/paper-invoice.ts` `ppGapList` (`for(const c of s.paperX?.cancelled??[])if(!nxt||!c.at||c.at<nxt.declaredAt)put(c.no)`).
  - **How it happened:** since R1, the invoices in that list are limited to the outage's own dates, but the cancelled numbers are not. The range runs from the first number (or the lowest number in the list) to the highest, so an old cancelled number widens it, and the earlier outage's entered numbers, now outside the list, show as gaps.
  - **Case A (new with R1):**
    1. Outage 1: `M0001` is marked cancelled (a spoilt leaf); `M0002`-`M0005` are entered and confirmed; outage 1 is closed.
    2. Outage 2 is opened without a first invoice number (the field is optional) and `M0006`-`M0007` are entered.
    3. The outage 2 list is {0001, 0006, 0007}, so the gaps are `M0002`-`M0005`. They show as "neither entered nor marked cancelled" and are **hard** blockers.
    4. They cannot be marked cancelled (`PAPER_NO_DUPLICATE`: they are in use), and the Owner's reason only overrides the FO-23 totals. **Outage 2 can never be closed**, and the next outage can never be opened.
  - **Case B (already there in lanes 3-4, still there):** the last leaf of a book, `M0050`, is torn and marked cancelled when the book arrives. Outage 1 opens with first number `M0012` and uses `M0012`-`M0013`. The highest number is 50, so `M0014`-`M0049` are listed as gaps, and the same dead-end follows.
  - **Fix:** count a cancelled number only when it lies between the outage's own lowest and highest entered numbers (or its first number), or when it was marked inside the outage window. Use the same rule on both sides.
  - **Tests:** R1 without a first number, and case B, on both sides.
  - The builder's `R1_…` test passes only because it types `firstInvoice: "INV/2627/M0013"` and no earlier number is cancelled.
- **M2. The paper-shift form cannot enter paid-outs, so every paper shift with paid-outs books a false cash short** (prototype page, which is also the production page).
  - **Where:** `features/paper/PaperPage.tsx:156` always sends `paidOuts:[]`, and the form has no paid-out field.
  - **How it goes wrong:** expected cash = opening + cash receipts − paid-outs − handover. With the paid-outs missing, the counted cash is lower than "expected" by exactly the paid-out total. Since the S3 fix, `EnterShiftAsync` / `accCashDifference` book that difference as **cash short** on the paper date.
  - **Case:** opening Rs 5,000, receipts Rs 4,510, paid-out FO-12 Rs 200 (a taxi), handover Rs 4,310, counted Rs 5,000. Typed without the paid-out, expected is Rs 5,200, so the difference is −Rs 200. That needs a reason, and above Rs 200 the Owner. A Rs 200 cash short is booked in the ledger although no cash is missing.
  - **Made worse by the page itself:** line 167 tells the desk "Keep them on the paper shift sheet", but the sheet has nowhere to put them. The only workaround, adding the paid-outs to "Handed over", mislabels the handover.
  - **Fix:** add a paid-out list to the form (number, purpose, amount; the command already takes them). Add a page test that sends one.

## Should-fix

- **S1. The GST summary tie now fails whenever a paper invoice's GST differs from HCC's, and the message gives the wrong cause.**
  - **Where:** `GstSummaryQueries.cs:71-74`.
  - **What it compares:** tie1 = books output GST (HCC's own per-line GST, from the charge events) against the GSTR-1 working summary, which now reads the **paper** lines (DEC-327).
  - **When it fires:** totals agree (`PAPER_TOTAL_MISMATCH`), but slab CGST / SGST may differ by up to 5 paise per slab and component, or by any amount the Owner accepted with a reason. The summary then reports a difference and blames "a sale booked without an invoice … or an invoice dated in another month".
  - **What is at stake:**
    - GSTR-3B liability and set-off are taken from the books (HCC figures) while GSTR-1 reports the paper figures, so the two returns differ by the summed tax variance.
    - So the register and GSTR-1 tie to each other, but **not to the ledgers or the GST summary**, whenever variance is not zero. The builder's statement that they still tie holds only for a paper invoice with zero variance, which is what the tests use.
  - **Fix:** subtract the confirmed paper tax variance of the month (the paper-rounding report total) in the tie, with its own line "paper invoices: GST as written differs from HCC's by Rs x". Or book the paper GST, which is a CA question (C8).
- **S2. GSTR-1 table 13 MAN row: the from / to numbers ignore the cancelled numbers.**
  - **Where:** server `Gstr1Summary.Build(…, manualCancelled)` and prototype `gstr1.ts` `manual()`.
  - **What is wrong:** first / last come from the entered numbers only, while the total adds the cancelled ones. With entered `M0012`-`M0015` and `M0016` cancelled, the row reads "M0012 to M0015, total 5, cancelled 1": five numbers in a range of four.
  - **With only cancelled numbers:** the row has empty from / to.
  - **Unexplained gaps:** a gap outside an outage (lanes 1-2 paper bills have no gap check) makes total = entered + cancelled smaller than the printed range, and nothing flags it.
  - **Fix:** take first / last over entered and cancelled numbers of the period, and show a warning when total < last − first + 1.
  - **Smaller issue:** a MAN row already holding cancelled invoices has its `Cancelled` overwritten by `manualCancelled` (server `docs[at] with { Cancelled = manualCancelled }`). Today a paper invoice cannot be cancelled, so this is latent.
- **S3. The deadline ignores the month of the paper documents.**
  - **Where:** `PaperReentryRules.DueAt` and `ppDueAt` take the 11th after the **restoration**.
  - **Case:** an outage from 28 Nov to 12 Dec. The November GSTR-1 (with the 28-30 Nov paper bills) was due on 11 Dec, before the restoration, yet the view shows the deadline as 13 Dec 00:00 (+24 h) and is not red on 12 Dec.
  - **What is right:** the 11th rule matters only for a restoration on the 10th or 11th; month and year ends are computed correctly (31 Dec gives 1 Jan; 12 Dec gives 13 Dec; December rolls over to January); the flag is shown only when not Closed and never blocks.
  - **Fix (CA question):** due = the earlier of the 24 hours and the 11th of the month after the **first outage day**; red at once if that has already passed. A restoration with no time is counted from 00:00 (note N5).
- **S4. Guest names in the re-entry report are not masked** (privacy).
  - **Where:** `PaperReports.cs` (`PaperReentryReport` column `who`, a plain `T("who", …)`) and the prototype `PAPER_REENTRY_COLS` `who`.
  - **What leaks:** the column carries the buyer or guest name (server `buyer_name`; prototype `guest · room`) with no `GuestName` mask. `MoneyMasker.ApplyMasks` masks guest names when names are not visible (export or sharing); `party` in the paper register is masked, this column is not.
  - **Fix:** give `who` `ReportMask.GuestName` / `mask:'guestName'`, or split the name from the note.
- **S5. "Take back" a cancelled number sends a reason the user never typed.**
  - **Where:** `PaperPage.tsx:192` sends `reason:'cancelled by mistake, the form is fine'`.
  - **Why it matters:** the audit line `PAPER_NUMBER_RESTORED` then carries words nobody wrote. Un-cancelling changes the table 13 count of a month, which is exactly what the month lock (C5) guards.
  - **Fix:** ask for the reason as Reject and Release do.
- **S6. The paper SAC follows the words of the line, and a room line that names breakfast becomes food.**
  - **Where:** `PaperInvoiceRules.CategoryOf` / `ppCategoryOfDesc`. The two are identical, which is good, and they check food words **before** room words.
  - **Case:** "Room 105, 2 nights with breakfast (CP)" gets SAC 996331 (food) in table 12 instead of 996311 (accommodation). Tax is unchanged (5 % either way); the HSN / SAC summary is wrong.
  - **Same for:** "extra bed" and "late check-out" go to 999799, whereas HCC posts late check-out at the room slab (SF3 B2; that SAC is an open CA question).
  - **Fix:** test room words first when the line names a stay or room number, or let the desk pick the category per line.
- **S7. Twin difference in the CC-03 log.** The prototype `ppOutageLog` lists **every** cancelled number in every outage's log (no date or neighbour filter, `paper-invoice.ts`), while the server `LogAsync` lists only those marked inside the outage window and before the next outage. The page's Log tab and `rpt.admin.paper-reentry` therefore differ between the prototype and production. Use the server rule; it becomes the same as the M1 fix.
- **S8. Phone rules on the new page** (by reading, to confirm in the screen pass):
  - text, number and select inputs are 44 px (`y-paper.css` `.paper-f input,.paper-f select{min-height:44px}`; only date inputs get 48 px from `z-touch.css:5`) against the 48 px phone rule;
  - the Log tab is a `<table>` with `overflow-x:auto` on the phone (cards, not tables, on the phone);
  - the invoice entry form (header plus up to 8 lines of 6-7 fields) is one long task on the phone, against FIT rule DEC-213 that a task never scrolls; it probably needs a sub-screen per line or a "next line" step.

## Notes

- **N1. No double counting found in lane 5.**
  - A confirmed paper invoice is one `ivc.invoice` row (doc type ManualInvoice, created only on Confirm; nothing is created while Needed or Pending). Its lines are now the typed lines (`PaperInvoiceService.cs:216-223`, kind `paper`).
  - The prototype's `gstr1Documents` skips the system builder for any stay that has a `paperInvoice` (`continue`), so a paper stay is never also an INV document. A release removes the paper row before the system invoice is issued, in the same transaction (audit-2 N1 of lanes 1-2).
  - The paper register and rounding reports read `ivc.paper_invoice`, never GSTR-1.
  - Folio, cash book and ledgers keep HCC's figures as DEC-327 says (see S1 for the consequence).
- **N2. Invoice register.**
  - MAN sorts after CRN on both sides (`SeriesOrder` 5).
  - The round-off column is real; `TaxEntry.Total` (server) and `entryFigures` (prototype) now add round-off, which is 0 for every system invoice.
  - The paper column comes from `ivc.paper_invoice` joined by invoice id.
  - Net = the paper total, which equals the HCC folio total (`PAPER_TOTAL_MISMATCH`), so the payment split still ties to the net. The GST column ties to GSTR-1, not to the books (S1).
- **N3. The three reports.**
  - They are registered on both sides; both `catalogue.json` files list 128 reports (builder: `rpt-catalogue --check`). Columns and words match the prototype's `paper-reports.ts`.
  - The `rpt.admin.paper-reentry` id is accepted: the id pattern has no `ops` area.
  - Access: `PERM-ACC-013` = Owner and Accountant only (`4245_acc_tds_rbac_seed.sql:8-9`). Housekeeping and maintenance see nothing (DEC-061).
  - The **Manager and Reception, who run the outage, cannot open these reports**, only the page's own Log tab. That is acceptable, but it is a choice the owner may want to know about (O8).
  - Goldens were accepted by the builder; I did not re-derive them.
- **N4. The re-print.**
  - Server: the copy mark is printed under the title and the round-off line is shown (text and HTML renderers); the lines are the stored paper lines.
  - Prototype: `paperInvoiceCopyDocument` carries the title "Tax invoice - COPY of manual invoice", the note and the round-off row.
  - Twin difference: the server keeps the title "Tax invoice" and prints the mark as a second line. Both are clearly a COPY, and neither prints "Original".
  - The folio line `ppFolioLine` shows no system number.
- **N5. Month lock on cancel / un-cancel (C5 default).**
  - Cancel checks the request date and today on both sides (server IST `Now+5:30`, prototype clock date).
  - Un-cancel checks the day the number was marked (server `CancelledOnAsync`, IST of `cancelled_utc`; prototype `at`). That matches the day GSTR-1 counts it (`ManualCancelledCountAsync` uses the same IST day).
  - Other doors that touch the MAN row (Enter, Confirm) already check the paper date.
  - **One check differs:** the server `EnsureNotLockedAsync` checks the accounting-day lock and the year lock only; the builder says a GST month lock locks every day. The prototype also checks `accMonthLocked` directly. I did not verify the server's month-lock-to-day-lock link.
  - The deadline with no restored time counts from 00:00, which makes it earlier (both sides, the same).
- **N6. Tally narration.** Not having it leaves no gap specific to paper invoices: no sales voucher carries any invoice number today. The real paper-specific gap is the figures: Tally gets HCC's GST, while GSTR-1 gets the paper's (S1).
- **N7. Lane 6, server refusals.** The page only calls existing commands (`PAPER_*`, receipts, shifts), whose server permission checks were audited in lanes 1-4. Two examples: Reception can see Restore / Close / Countersign, which are refused on the server (PERM-INV-007 / -003) and hidden or disabled on the page (`can`, `user.role==='Owner'`); Confirm / Reject / Release are behind `permission('approve')`. No new endpoint.
- **N8. Lane 6 other checks.**
  - Colours: `y-paper.css` uses tokens only (`var(--muted|--line|--danger-text|--success-text|--surface|--ink)`), and `PaperPage.tsx` has no hex colour.
  - The FO-12 warning is present (line 167), but see M2.
  - Navigation: `p:['checkout','approve']` gives Owner, Manager and Reception.
  - The five `SUB_SCREENS` entries are present; feature `paper` with prefix `PAPER_` exists on both sides (`FeatureCatalog.cs`, `feature-catalogue.ts`).
  - Panels are `ScrollPanel` (lists scroll inside their panel).
- **N9. Rules kept.**
  - No migration in the range; SCHEMA is not changed (only the optional `Receipt.paperAt`).
  - No new permission id; no route change (no endpoint file in the range; `_role-reads.json` is untouched).
  - No real guest names or mobile numbers in any added line: the fixtures use fictional names, and the only `mobile` hits are code.

## What a screen pass must look at (the page was never seen in a browser or emulator)

1. Phone at 360 px and 412 px, text 1.0 and 1.3: all five tabs, no sideways scroll, every button **and input** 48 px (S8), the Log tab as cards or a contained table.
2. Invoice entry with 8 lines on the phone and the tablet: does the task scroll (DEC-213)? Where are the Enter button and the 5-paise band message?
3. Outage tab:
   - the restoration form with the 24-hour / return-date words;
   - the red overdue state (set the clock past the deadline);
   - the close blockers list with long gap lists;
   - the Owner reason field;
   - Countersign shown to the Owner only.
4. Receipts and shifts: the cash-limit WARNING text after a large paper cash receipt; the paper-shift form once paid-outs exist (M2); a difference above Rs 200 as a Manager.
5. Numbers: bill book, cancel, take back (S5 reason), the gap list after M1.
6. The folio dialog for a confirmed paper stay: the folio line and the COPY re-print (desktop print preview and phone `printDocument`).
7. Dark and high-contrast themes on the new classes (`paper-warn`, `paper-block`, `paper-late`).
8. Role checks: Reception sees no Restore / Close / Confirm; Accountant, Housekeeping and Maintenance have no nav entry; the page is hidden when the Owner switches off feature `paper`.
9. Print of the Log tab (CC-03), where `@media print` hides the forms.

## Owner / CA questions

- **New:**
  - **C8:** GSTR-1 now reports the paper GST (DEC-327) while the books and GSTR-3B carry HCC's GST. Should the books take the paper GST, or is the summed variance (paise per invoice) acceptable with a line in the GST summary? (S1)
  - **C9:** the re-entry deadline. Should it run from the 11th after the **first outage day** rather than after the restoration? (S3)
  - **C10:** the SAC of a paper room line that mentions breakfast or a meal plan. (S6)
  - **O8:** should the Manager see the three paper reports (today Owner and Accountant only)? (N3)
- **Standing, with the builder's defaults:**
  - O7: a second outage on the restoration day (default: at or after the restored time);
  - C5: month lock on cancel and un-cancel (default: refused while locked);
  - O3, O4, O5, O6, C6, C7;
  - O1 follow-up: the 30-day release;
  - O1, O2, C1-C4.

## Not checked

- **No tests, builds or screens run** by this audit. The builder reports, all through the lock tool:
  - server Invoices 112/112 and Reporting 267/267;
  - prototype `npm test` 3807/3807;
  - other server projects run on a slightly earlier tree.
- The goldens of the three new reports and of the changed invoice register: values not re-derived.
- The GST month lock: that it really locks every day on the server (N5).
- The prototype GST summary tie (I read only the server `GstSummaryQueries`; the prototype twin presumably has the same S1 behaviour).
- `stream-pap-ui.mjs` beyond its names: the page was rendered in tests only.
- The messaging trigger on a paper `ReceiptRecorded`, reports for a reopened day, and audit-1 notes 1, 3, 4, 5, 6 of lanes 3-4 (still open, as agreed).
