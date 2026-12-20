# TN1 — audit of fix round 1 (Opus)

Lane `tn1`, branch `claude/tn1`, fix commits `0de042d0..76936f40` (10 commits), report `tn1-DONE.md` section 7. First audit: `tn1-AUDIT.md` (verdict FIX, A1–A11). The auditor read code and diffs only and changed no product code. Date 20 Dec 2026.

## Verdict: **PASS WITH NOTES**

All three must-fix findings (A1–A3) and the should-fix findings (A4, A5) are fixed. A6 is fixed. A7 and A9 are written up as owner / CA questions, not decided. No new defect found. The notes below are small and none blocks the merge.

**I ran no tests**: no `npm test`, no `tsc`, no `dotnet build` / `dotnet test`, no gate, no emulator (other sessions held this PC). The builder's counts (prototype 3757/3757, MoneyMasters 29, Meas 231, Reporting 267, Billing 181, red checks) are taken from the report, not re-run. Every verdict below is a code-path, schema or arithmetic check.

## Findings

| # | Verdict | Evidence |
|---|---|---|
| A1 payment-method lookup order | **fixed** | Server `PaymentMethodBook.cs:62-65`: name (ordinal) → `FormerNames` (ordinal) → code (`ToUpperInvariant`) → name `OrdinalIgnoreCase`, on the trimmed value. Prototype `money-master.ts:80-81`: `byName` → `old` (rename history) → `byCode(upper)` → `byLower`, same order. Tests corrected on both sides: `Find("Wallet")` = QR (earlier name beats the case-different "wallet"), `Find("wallet")` = WALLET2; the cu-pay-b example added on both sides (`TN1_an_earlier_name_beats_another_rows_code`, `[TN1-PM]` s2: "Wallet" → PAYTM, "WALLET" → the code row), plus `SameRow` both ways. No other lookup copy: `FormerNames` is used only by `SqlPaymentMethodSource` (loads it); `byLower` / `renames(` only in `money-master.ts`. |
| A10 trimming | **fixed** | Prototype now trims once (`String(v).trim()`) before every step; tests `"  Counter UPI "` on both sides. |
| A2 credit note on late check-out / upgrade / discount | **fixed** | `SqlAnalyticsInputSource.cs:178-189`: a correction line with no `reverses_charge_id` takes, in order, the kind of the invoice line it credits (`ivc.credit_note_line.folio_charge_id` → `ivc.invoice_line(invoice_id, invoice_line_no).kind`, or, when that line is itself a correction, the kind of the charge its source reverses), then the kind of the revision invoice line it sits on (`ivc.invoice_line.source_line_id`), then the GST category, then its own kind. Checked against production posting: `InvoiceService.cs:301-305` stores the charge ids `PostCreditAsync` returns as `folio_charge_id` (`SqlInvoiceStore.cs:412,427`); invoice lines carry `BillingCodes.Code(l.Kind)` (`FolioInvoiceSource.cs:57`); a bill correction's revision line carries the **original** kind with the replacement charge as source (`BillCorrectionService.cs:185`). So the joins follow the real links. Both derived tables are grouped by charge id (one row per charge, no fan-out) and filtered by `@p`. Test `TN1_A2_…` (property D): late check-out credit → room 300000 / other 0; discount + full credit → all 0; bill correction 1,000 → 1,200 → room 300000 / other 120000. Hand figures agree. The earlier C-fixture test is unchanged. |
| A3 utilities window | **fixed** | `UtilitiesPerRoomReport.cs:101-106`: `windowEnd = min(to, monthEnd)` now bounds the spend; nights already stop at `to`. Test `TN1_A3_…` inserts a Rs 30,000 expense dated 20 Nov (after To = 5 Nov), asserts unit cost 1000 and cost per night 72,500 (580,000 / 8), and deletes the row in `finally`. |
| A4 prototype `packSummary` | **fixed** | `management-pack.ts:57`: skips a line with `reversalOf` and a line that some other line reverses, the same rule as `NightsSql` (`reversed_by_charge_id IS NULL`). Comp after posting: the mock (`services/mock/handlers/comp-stay.ts:52,69`) reverses the night with an `adjustment` line and posts a Rs 0 `room` line, so the pack now gives slept 1 / charged 0 / Rs 0, as the server. A move reverses with a `room` reversal plus a new line: now counted once. Rate re-post: original reversed, new line counted once. Test `[TN1-ZERO] A4` covers comp-after-posting and the moved night, as deltas against the same state without the booking. |
| A5 line endings | **fixed** | `MeasReportSqlTests.cs` at HEAD: 395 lines, 395 CRs (the lane base `434cb687` had 375 / 375; `0de042d0` had 0 — the bad commit). Against the lane base: `git diff --shortstat 434cb687 HEAD` = `--ignore-cr-at-eol` = 24 insertions, 4 deletions (the audit's 4 changed lines plus the 20-line A3 test). Over the fix range itself `0de042d0..HEAD` the two differ (395/375 vs 20/0) **because that range is the CRLF restore**, which is expected. Working-tree copy is CRLF too. |
| A6 undo after a failed folio removal | **fixed** | `routing.ts:92`: `mfRoutingUndo` returns `[]` when `cmds[failedAt]` is `SF_FOLIO_REMOVE`. Removals are planned last, so a failed removal means the routing already succeeded. Test `[TN1-R2] A6`: give-back + removal plan, removal fails → `[]`; control: a failed non-removal step after the give-back still yields 1 restore command. The version-less undo write (first audit, A6 4th bullet) stays a note, as the audit said. |
| A7 no-show as-of | **written up, not decided** | `tn1-DONE.md` section 5, first bullet: owner pick between arrival date and arrival + 1. Code unchanged (correct: it is the owner's choice). |
| A8 prototype utilities twin | note, unchanged | Report section 4 item 6 / section 7 keep it as a parity item; prototype not changed. Still to go on the parity list now that A3 is settled. |
| A9 study net vs pack gross | **written up, not decided** | `tn1-DONE.md` section 5, second bullet, joined to the CA net / gross question (item 5). |
| A11 items left | agreed, unchanged | Section 4 items 1-5. |

## New defects, weak tests, divergence

No new defect found. Points worth knowing:

- **Bisect hazard (note).** Commit `7609e14f` (A1) alone does not compile in the prototype (a stale `return` line); `c915d7de` removes it. HEAD is fine; the report says so. Only matters for a bisect.
- **A2 fallback chain (note).** When a credited invoice line is itself kind `correction` and its source charge reverses nothing (a bill-correction replacement line appearing as `correction` on an invoice), the `WHERE … <> 'correction'` drops it and the GST category is used. In production revision invoices carry the original kind (`BillCorrectionService.cs:185`), so I found no path that reaches this; it would fall back to the pre-fix behaviour, never worse.
- **A2 test shape (note).** Fixture D-3 credits only the late check-out line; production bill correction credits the whole old invoice (`CreditOnSourceReversalAsync`, full mode). Both paths (`cl` and `rl`) are still exercised and the result would be the same with a full credit (the room credit and room re-charge cancel), so not a weak test, just simpler than life.
- **A2 cost (note).** The two derived tables read every credit-note line and every invoice line of the property, with no date bound, on each study load. Grouped and single-statement, fine at hotel volumes; no plan was captured (the report says so). Watch it if the study gets slow after some years of invoices.
- **A6 control test (note).** The control case uses a synthetic plan (the give-back twice). It proves the guard is specific to `SF_FOLIO_REMOVE`; acceptable.
- **A1 divergence left (note, existed before TN1).** If two rows ever carried the same earlier name, the server picks the first row in list order, the prototype the row its rename map wrote last. Theoretical; renames to a name already used in history are rare.
- **A2 prototype (note).** No prototype twin of the study's credit-note filing was changed or checked; the prototype study does not model credit-note lines the same way. Add it to the parity list with A8 / A9 if a twin exists.

## Still to fix

- **Must:** none.
- **Should:** none.
- **Note:**
  1. Put A8 (utilities twin) and A9 (net study vs gross pack) on the parity list once the owner / CA answer.
  2. Owner answers A7; CA answers A9 with item 5.
  3. Optional: capture a plan for `LiveChargeSql` on a large data set when convenient.

## What I ran and did not run

- **Ran:** `git log` / `git diff` over `0de042d0..HEAD` (with and without `--ignore-cr-at-eol`), CR counts of `MeasReportSqlTests.cs` at `434cb687`, `0de042d0`, HEAD and in the working tree, reads of the posting code (`FolioInvoiceSource`, `InvoiceService`, `BillCorrectionService`, `SqlInvoiceStore`), the prototype comp-stay handler, and greps for other lookup copies.
- **Not run:** any test, `tsc`, build, gate or emulator. No red checks re-run.
