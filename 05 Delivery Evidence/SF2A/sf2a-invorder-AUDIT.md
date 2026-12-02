# SF2A lane `invorder` — audit (Opus)

Branch `claude/sf2a-invorder`, head 8cc73ba5, base a5f35b70. Auditor: Opus, 2 Dec 2026. Read: SF2A-CONTRACT §1–§3.3, F8 owner answer SFQ-15, SF-CONTRACT §2.1 / §5, the DONE file, `git diff a5f35b70..HEAD`, and the real code paths on both sides (prototype `execute` CHECKOUT, sync `money.ts` / `money-split.ts`, server `StaysCommands.CheckoutStayAsync`, `SplitCheckoutPort`, `InvoiceService` numbering, report SQL that reads invoice numbers).

## Verdict: **PASS WITH NOTES**

## 1. Is the new order applied in every path that numbers split-stay invoices?
Yes, and identically. Every path that can number a folio invoice of a split stay was searched (`fdmAllocate(s,'INV')`, `IssueFolioInvoicesAsync`, `FolioInvoiceSource.FolioKind`, every `status='Departed'` / `ReservationStatus.Departed`):
- **Prototype check-out** (`services/mock/handlers/folio.ts` line 433): `sfInvoiceOrder(...)` = rank company 0, Udhaar 1, group 2, guest 3, then letter. The other `fdmAllocate(s,'INV')` calls are the single-folio check-out (line 471), counter bills and bill correction (refused on a split stay) — not split paths.
- **Server check-out** (`StaysCommands.cs` line 233 → `SplitCheckoutPort.IssueFolioInvoicesAsync` line 60): `SplitFolioRules.InInvoiceOrder` = `OrderBy(InvoiceRank).ThenBy(Seq)`; `PayerKind` comes from the locked `bill.folio.payer_kind` (CHECK `guest|company|group|udhaar`). Same ranks as the prototype; unknown kind → guest on both sides. It is the only server caller.
- **"Issue invoice" afterwards / production sync** (`clients/sync/money-split.ts` `sfFoliosToInvoice` → `sfIssueInvoices`): same `sfInvoiceOrder`, one `IssueInvoice` per folio with step `invoice-<letter>`; the `money.ts` precheck uses the same list. The server has no bulk re-issue; its `IssueInvoice` numbers one folio per call.
- No path is left in letter order (the remaining "letter order" strings are only the within-rank tie-break and the `live()` helper that is not used for numbering).

## 2. Gap-free series and idempotency on the server
- The whole check-out runs in one `runner.RunAsync` transaction keyed by the Idempotency-Key: settle → Departed → outbox → folio invoices. `NextNumberAsync` advances the INV series inside the same transaction under a transaction-scoped `sp_getapplock` + `UPDLOCK, HOLDLOCK` row (same pattern as `SqlHallQuoteStore`, comment "as ivc.series"), so a failure at any point (including after the first of three invoices) rolls the series back: no number is burnt.
- Same key replay → stored result, no new allocation (asserted in `SfInvoiceOrderTests`: same numbers, still 3 invoices, `MAX(seq)` unchanged). New key → `StayRules.AssertCanCheckOut` refuses (`INVALID_TRANSITION`) before any allocation. `UX_ivc_invoice_source` (one invoice per folio) is a second guard against duplicates.
- Order is decided from the folio list read in the transaction, so a retry cannot reorder.
- "Issue invoice" afterwards is a sequence of separate requests: each is atomic and keyed per folio, so a repeat neither duplicates nor burns. Numbers follow the issue order but are adjacent only if no other INV document (counter bill, hall bill) is numbered between the calls — the series stays gap-free, which is what the law needs.

## 3. `Booking.invoiceNo` kept = folio A's number — anything wrong or misleading?
No statutory output reads it:
- GSTR-1 / invoice register / documents issued / GST by bill / SAC summary (`domain/gstr1.ts`, `reports/tax/shared.ts`) enumerate `sfInvoiceDocs` and use the folio view's own number; credit notes `against` = the folio view's invoice. Server tax reports and the Tally export are per `ivc.invoice` row; credit-note requests carry `invoice_id` (tested: a credit note on A is stored against A's invoice).
- Folio / tax-invoice / credit-note prints use `sfView(b, folio)` (prototype) and the folio's own `source_id` (server `DocumentSql`).
- Stay-level columns: guest register, user-wise activity (both sides) show folio A's number — the guest's bill, as before. Server `GuestsSql.BillNoExpr` joins `s.folio_id` (folio A) for the register and the charge's own folio for service lines; collection detail, credit bills, company credit / statement use the receipt's folio invoice (both sides).
- Pre-existing, not caused by this lane (lane reported it): the prototype refunds register and service-lines report show the stay number (A's) for a line or refund of another folio, while the server service-lines report shows the line's own folio invoice.
- When folio A is ₹0 (no invoice) the stay number falls back to the first in invoice order = the company's — acceptable and documented.

## 4. Why the full `npm test` exits 1 without a summary
Reproduced once by the auditor through the lock (node run directly, stdout + stderr captured): **2,595 PASS, 0 FAIL, then `node` itself exits 1 after 243 s, no FATAL / error text, no summary, no Windows Application-log crash entry**. Identical to the lane's run, so it is deterministic, not random.
- The process dies **inside** the last test of `stream-rpt-acc.mjs`, `[F7-R6] the accounting goldens have no drift` (it prints neither PASS nor FAIL). That test calls `goldenCheck(M, assert)` (`tests/rpt-golden/harness.mjs` line 62), which runs the three-way check for **every registered report on every golden case**, loading the large scenarios — the heaviest single test of the suite.
- The same two suites alone (`HCC_TEST_ONLY='^stream-rpt-(acc|built)'`, auditor run through the lock) pass **83/83, exit 0, 81 s**, and the lane ran every later suite green in two filtered runs (68/68, 879/879). So the failure needs the heap accumulated by the ~2,600 earlier tests in the one process (the runner keeps every suite's module state; `--max-old-space-size=8192`), i.e. a memory / process-size limit, not a test failure and nothing in this branch's code (invorder touches no report, accounting or golden code).
- The silent exit 1 (instead of the usual V8 "heap out of memory" message) points at the process being ended under memory pressure; the PC was also running another project's node test jobs (`E:\Projects\Engine` full runs) at the same time.
- **Not checked:** whether the base commit a5f35b70 stops at the same place (rule: one full run only). The FX gate on 12 Nov passed a full run of the same suites, so either the suite's memory or the PC's free memory has changed since. Suggest the gate runs `npm test` with nothing else heavy on the PC, and, if it repeats, run with `--trace-gc` or split the run (suites in separate child processes, or `goldenCheck` once in its own process).
- Side finding: the heavy-jobs log shows `sf2a-meassmall`'s `npm test` at 12:57:15Z with **no END line** — the job was killed while it held the lock, the mutex was abandoned and `sf2a-invorder`'s 13:01:30Z run started immediately (that run ended exit 1 after 93 s). Killing a locked job breaks serialisation.

## Other checks
- Scope: 22 files, inside the brief; contract §I7, §2.1, §5.2, §5.3, §5.7 corrected with "owner 2 Dec 2026, SFQ-15". No migration (4947 unused), no SCHEMA / APK bump, no shared marked-block file, no phone-layout file. Line endings: `git diff --stat` = `--ignore-cr-at-eol`.
- Tests fail without the change: new prototype / sync / server tests assert `[C, B, A]`, `B = n, A = n+1`, `IssueInvoice C, B, A`; the old letter order gives `[A, B, C]`. Existing goldens were changed minimally (order only; amounts A 1,850 / B 9,450 / Σ 11,300 unchanged).
- DONE file claims match the branch.

## Notes (not blocking)
1. **"Issue invoice" button hides after a partial issue** (pre-existing, lane's §5): `03 Prototype/src/features/folio/modals.tsx` line 30 and `03 Prototype/src/mobile/money/Folio.tsx` line 123 hide the action when `b.invoiceNo` is set; after the company invoice is issued and the guest's is refused, the loader sets `Booking.invoiceNo` to the company number, so folio A can no longer be invoiced from the UI. Right: show the action on a split stay while `sfFoliosToInvoice(b).length > 0` (Folio.tsx is already in the FIT `FROM_MAIN` list). Follow-up lane.
2. Default "letter order among several guest-payer folios" (A guest, B guest, C company → C, A, B) contradicts the brief's "(A last)" when there are two guest-payer folios: owner to confirm.
3. Decision Register DEC-279 and the CLAUDE.md F8 paragraph still say "letter order" (rule 9: orchestrator to update).
