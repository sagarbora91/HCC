# SF2B lane `inv` - DONE

Branch `claude/sf2b-inv` (base `claude/sf2b` 341b99e7). Owner answers of 2 Dec 2026: SFQ-8, SFQ-11 and the three SF2A leftovers. No migration used (4950-4952 untouched), no golden moved, no schema/SCHEMA change.

## Rule now in force (prototype and server the same)
1. **SFQ-8.** At check-out every live folio of a split stay that has at least one posted line (any line, also a reversed one) gets a tax invoice in the DEC-294 order, also when its total is 0. A folio with no line at all gets none (default). "Issue invoice" afterwards follows the same rule. The Rs 0 invoice prints its lines with a total of 0.00, is in the register and documents-issued report, and adds 0 taxable value and 0 tax to GSTR-1. Single-folio stays: prototype already numbers every stay at check-out (Rs 0 included) and the server issues for any folio with lines through IssueInvoice, so nothing changes and no golden is at risk.
2. **SFQ-11.** `BILL_CORRECTION_REQUEST` takes `folio` / `folioSeq` (default A) on a split stay and corrects that folio's invoice only: Owner approval, reason rules as single-folio, old number kept as superseded (kept per folio in `SFFolio.invoiceRevisions`), new number from the INV series, other folios untouched, buyer stays the payer, credit note and new lines carry the folio. Refused with `SF_FOLIO_NO_INVOICE` when the folio has no invoice. A pending correction/credit note on one folio does not block another. The balance after a re-issue is settled by PAYMENT on that folio. Server: `RequestBillCorrection` already works per invoice (= per folio); the refusal `EnsureNoBillCorrection` / `SF_SPLIT_BILL_CORRECTION` is removed; request gains optional `Folio` letter (must match the invoice's folio: `SF_FOLIO_UNKNOWN`; unknown number with a folio: `SF_FOLIO_NO_INVOICE`); register row gains `Folio`.
3. **Issue-invoice button.** Pure helper `sfIssueInvoiceDue` (domain/folio-split.ts): split stay shows it while `sfFoliosToInvoice(b).length>0`, single-folio stay while no number. Used by `features/folio/modals.tsx` and `mobile/money/Folio.tsx`. `sfFoliosToInvoice` moved to the domain; the sync client re-exports it.
4. **Own-folio number.** Refunds register and service-lines report use `sfFolioInvoiceNo` (prototype). Server twins (`P2BSource.RefundsAsync`, `ServiceLinesReport` via `GuestsSql.BillNoExpr`) already select the invoice by the row's own `folio_id`: no code change; proved by an integration assertion (service lines).
5. **Pickup-pace basis text** names snapshot rooms vs booking revenue incl. GST (prototype, server, catalogue md).

## Files
Prototype: `domain/streams/folio-split.ts` (helpers, `invoiceRevisions`, view keeps revisions, reason `SF_FOLIO_NO_INVOICE`), `domain/streams/bill-correction.ts` (optional `folio` param on `blcRefusal` / `blcInvoiceDate`), `domain/types.ts` (`BLCCorrection.folio?`), `services/mock/handlers/bill-correction.ts`, `handlers/folio.ts` (CHECKOUT invoice loop, PAYMENT correction-balance block, wording), `features/folio/{modals.tsx,SplitLogic.ts}`, `features/lfmoney/{modals.tsx,GuestMoney.tsx}` (folio picker), `mobile/money/Folio.tsx`, `clients/sync/{lfmoney.ts,money.ts,money-split.ts}`, `domain/reports/{p2-b/refunds.ts,p2-a/service-lines.ts,tax/bill-corrections.ts,meas-revenue/pickup-pace.ts}`.
Server: `SplitCheckoutPort.cs`, `BillCorrectionService.cs`, `SplitFolioRules.cs`, `SqlBillCorrectionStore.cs`, `BillCorrectionsReport.cs`, `PickupPaceReport.cs`.
Docs: SF-CONTRACT (paragraphs: invoice number note §2.1, bill-correction table row, error list, §5.2 invoice rule, decision (b)), report catalogue (bill-corrections purpose, pickup-pace basis).
Shared files touched: none of the append-only ones. FIT allow-list: `mobile/money/Folio.tsx` already listed. Line endings kept (`--stat` equals `--ignore-cr-at-eol`).

## Existing tests changed (old rule)
- `tests/stream-sf2a-invorder.mjs`: title/message of the "no line" test (A is empty, still no invoice) - SFQ-8.
- `tests/sync-f8c-split.mjs`: the split-stay correction no longer refused; now asserts the request carries the folio's invoice number and letter, and a folio without invoice is refused before any request - SFQ-11.
- `Hcc.Billing.Tests/SplitFolioTests.cs`: removed the two assertions on `EnsureNoBillCorrection` (method removed) - SFQ-11.
- `Hcc.Integration.Tests/F8Tests2SplitTests.cs`: M3 test (refusal) replaced by re-issue test; new SFQ-8 test.

## Tests
New: `tests/stream-sf2b-inv.mjs` (10 tests: Rs 0 invoice + order, register / documents / GSTR-1 unchanged, empty folio none + retry burns no number, button helper, re-issue on B, second correction chain, refusals, own-folio numbers on both reports, folio letter on bill-corrections report, basis text); server `F8_TESTS2_M3_...reissues...` and `F8_TESTS2_SFQ8_...`.
Results (all passed, 0 failed): `npx tsc --noEmit` 0 errors; `npm test` 3457/3457 in 4 processes (860 + 839 + 880 + 878; includes `tests/stream-sf2b-inv.mjs` 10/10 and `[FIT]`); `Hcc.Integration.Tests --filter F8Tests2SplitTests` 7/7; `Hcc.Billing.Tests` 86/86; `Hcc.Invoices.Tests` 58/58; `Hcc.Reporting.Tests` 259/259; `dotnet build Hcc.slnx` 0 warnings, 0 errors.

## Not verified
Full `Hcc.Integration.Tests` project and other server projects not run (only those listed). Phone and desktop screens (folio picker in the correction dialog, button) not viewed in a browser. Real SQL run of the bill-corrections report folio-letter SQL (only compiled) and of the refunds register own-folio number. Sync mapping of a server correction `folio` is untested against a live server. No gate run (`Start-Gate`).

## Defaults used
- Folio with no line at all: no invoice. A folio with only a reversed night and its reversal counts as "has lines" (nil invoice).
- Bill-corrections report: no new column (the golden lists columns); the folio letter is appended to the Room cell on split stays only ("106 · folio B").
- Server "no invoice yet" is reachable only when the request names a folio letter with an unknown number; otherwise NOT_FOUND as before.
- Correction on a split stay with no folio named: folio A.

## For the CA
Nil-value (Rs 0) tax invoice in GSTR-1 (documents issued, no taxable value or tax). Re-issued folio invoice: credit note + new invoice per folio under s.34 window as for single-folio stays.

## Open questions
None. Possible later: a Rs 0 invoice of a folio whose lines are all reversed may be unwanted by the CA.

## SF-CONTRACT paragraphs corrected
Lines for invoice number back-compat (§2.1), bill-correction row, error-reason list, §5.2 invoice rule, proposed-decision (b).

## Defaults used (added in fix round 1)
- A Rs 0 (nil) invoice cannot be corrected: refused when the request is made, on both sides, typed reason `SF_NIL_INVOICE_CORRECTION`, single-folio and split stays alike (the same code path serves both; no golden moves). Conservative default pending the owner / CA.
- The correction dialog opens on the folio on screen (opener passes it); the picker stays.

## Open points (audit notes)
- Party sub-ledger: a re-issue on a company folio posts like any folio line; `1110/<company>` is neither extended nor reduced by it (same as a single-folio company-credit stay today; open owner/CA item SFQ-18).
- Pre-existing, not this lane: GSTR-1 lists a correction's credit note against the folio's current (new) invoice number.

## Fix round 1 (audit be8a7e13, verdict FIX)
1. **Rs 0 invoice re-issue (Medium):** refused at the request on both sides with `SF_NIL_INVOICE_CORRECTION` and the words "This bill is for Rs 0, so there is nothing to credit. Raise a new charge or ask the Owner." Prototype `BILL_CORRECTION_REQUEST`, server `BillCorrectionService.RequestAsync` (before any insert). Tests: prototype `a Rs 0 invoice cannot be corrected...`, server `F8_TESTS2_SFQ8_...` (no approval or correction row left, invoice count and series untouched).
2. **Correction-balance payment (Medium):** prototype LF-BILL block now refuses cash on a company folio (`SF_COMPANY_FOLIO`, DEC-076) and an unknown folio letter (`SF_FOLIO_UNKNOWN`, no fallback to A). Test: `correction balance on a company folio...`.
3. **Dialog folio (Low):** booking-action slots receive `folio` (desktop `modals.tsx`, phone `Folio.tsx`, registry type); `GuestMoney.tsx` opens the dialog with it.
4. **folioSeq (Low):** new helper `sfFolioLetter` (1..4 -> A..D) used by the mock handler and the sync client. Tested with `folioSeq:2` and an unknown `folioSeq:9`.
5. **Test gaps (Low):** buyer name + GSTIN + B2B of the re-issued folio B invoice asserted on both sides; the constant-vs-itself assertion in `SplitFolioTests.cs` removed; server M3 retry asserts the "already superseded" message.
6. DONE text: Room cell is "106 · folio B" (fixed above).

Fix round 1 test results (all passed, 0 failed): `npx tsc --noEmit` 0 errors; `tests/stream-sf2b-inv.mjs` 13/13; `npm test` 3460/3460 in 4 processes (860 + 842 + 880 + 878); `dotnet build Hcc.slnx` 0 warnings, 0 errors; `Hcc.Billing.Tests` 86/86; `Hcc.Invoices.Tests` 58/58; `Hcc.Integration.Tests --filter F8Tests2SplitTests` 7/7.

## Merge rule (SFQ-8 with SFQ-5)
Orchestrator ruling at the merge of lane `inv` with lane `move`: a folio whose only lines are charges moved away to another folio gets NO tax invoice (a moved-away charge is not a supply of that folio). Every other folio with a posted line still gets one, also at Rs 0; a charge plus a plain reversal (not a move) keeps its nil invoice.
- **Server:** `IBillingStore.MovedAwayChargeIdsAsync` (new, `SqlBillingStore`: charges of the folio that are the original or the reversal of a `bill.charge_move` row, read in the command transaction) and `FolioHasLiveLineAsync` (feeds `SplitFolioRules.FolioHasLiveLine`). `SplitCheckoutPort.IssueFolioInvoicesAsync` uses it instead of "any line": an emptied folio gets no number, no `ivc.invoice` row, and is not an error at check-out. `FolioInvoiceSource.LoadForIssueAsync` (the single `IssueInvoice` path) refuses an emptied folio with "There is nothing to invoice on this folio." (same message and code as an empty folio). Single-folio stays unchanged (no moves; an empty folio keeps its old order of checks).
- **Prototype:** already in place (`sfFolioHasLines` delegates to `sfFolioHasLiveLine`); pinned by a test.
- **Files:** `08 Production/src/Hcc.Application/Billing/BillingPorts.cs`, `SplitCheckoutPort.cs`, `Invoices/FolioInvoiceSource.cs`, `Hcc.Infrastructure.SqlServer/Billing/SqlBillingStore.cs`; tests `tests/Hcc.Integration.Tests/F8Tests2SplitTests.cs` (2 new), `03 Prototype/tests/stream-sf2b-inv.mjs` (1 new); `02 Planning/agents/SF-CONTRACT.md` section 5.2 sentence corrected.
- **Tests:** server `F8_TESTS2_SFQ8_with_SFQ5_a_folio_emptied_by_a_move_gets_no_invoice_and_burns_no_number` (split stay, the only charge on B moved to A, check-out: one invoice for A, series starts at 1, B has no invoice, direct IssueInvoice for B refused) and `F8_TESTS2_SFQ8_a_folio_with_a_charge_and_a_plain_reversal_still_gets_its_nil_invoice` (laundry + approved correction reversal on B: nil invoice still issued, 2 invoices). Prototype `a folio emptied by moves gets no invoice and burns no number; a plain reversal (not a move) keeps the nil invoice`.
- **Results (all passed):** `dotnet build Hcc.slnx` 0 warnings, 0 errors; Hcc.Billing.Tests 104/104; Hcc.Invoices.Tests 58/58; Hcc.Integration.Tests (F8 and Sf filter) 42/42; `npx tsc --noEmit` 0 errors; prototype `npm test` 3476/3476 in 4 processes (the filter variable did not take effect through the lock quoting, so the full prototype suite ran, which includes the new test).
- **Not verified:** the prototype plain-reversal case is pinned at helper level (a reversal line added to the state), not through a reversal command; full Hcc.Integration.Tests and other server suites not run; no SQL-level test of `MovedAwayChargeIdsAsync` apart from the integration test.
