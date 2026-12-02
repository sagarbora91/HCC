# SF2A lane `invorder` — invoice numbers on a split stay: company first (DONE)

Branch `claude/sf2a-invorder` from wave base a5f35b70. Owner answer **SFQ-15 (2 Dec 2026)**: the company folio takes the lower number, the guest after.
Executor: Opus. Date: 2 Dec 2026.

## 1. The rule now (prototype and server identical)
At check-out of a split stay, after every folio is settled, one tax invoice per non-zero folio is numbered from the one INV series in **invoice order**:
**company folios → Udhaar folios → guest-payer folios**, letter order within each group. Folio A is a guest folio, so it comes after every company and Udhaar folio.
- Two folios (golden): company B = n, guest A = n+1.
- Three folios A guest, B Udhaar, C company: C = n, B = n+1, A = n+2.
- Four folios A guest, B guest, C company, D Udhaar: C, D, A, B.
- Single-folio stay: unchanged (one invoice, next number).
- ₹0 folio: still no invoice (SFQ-8 unchanged, waits for the CA).
- "Issue invoice" afterwards (hotel GSTIN missing at check-out, SFQ-19): the folios still without a number are issued in the same invoice order, one `IssueInvoice` per folio, step key `invoice:<booking>:invoice-<letter>`.
- Idempotency / gap-free: prototype `execute` replays a keyed CHECKOUT with the stored state; server `CheckoutStay` with the same Idempotency-Key returns the stored result; a second check-out is refused (`INVALID_TRANSITION`) before any number is allocated; `f.invoiceNo` already set is never re-allocated.
- `Booking.invoiceNo` (prototype back-compat single number) = **folio A's invoice**, else (A ₹0 / not issued) the first number in invoice order. Before this lane it was "first in letter order", which equalled A's whenever A had one; that meaning is kept so every screen / report that reads one stay number keeps showing the guest's bill (see §4). Tax documents never use it (they enumerate `sfInvoiceDocs`).

## 2. What changed (files)
Prototype (`03 Prototype`):
- `src/domain/streams/folio-split.ts` — new block `SF2A-INVORDER`: `SF_INVOICE_RANK` (company 0, udhaar 1, group 2, guest 3), `sfInvoiceOrder(folios)`, `sfStayInvoiceNo(folios)`.
- `src/services/mock/handlers/folio.ts` — CHECKOUT of a split stay allocates in `sfInvoiceOrder`; `Booking.invoiceNo` via `sfStayInvoiceNo`; comment updated; import line extended.
- `src/clients/sync/money-split.ts` — `sfFoliosToInvoice` (Issue invoice afterwards) in invoice order; loader's `Booking.invoiceNo` via `sfStayInvoiceNo`; SFQ-19 warning text ("company folio first, the guest after").
- `src/clients/sync/money.ts` — comment only.
Server (`08 Production`):
- `src/Hcc.Domain/Billing/SplitFolioRules.cs` — block `SF2A-INVORDER`: `InvoiceRank(payerKind)`, `InInvoiceOrder(folios, kind, seq)`.
- `src/Hcc.Application/Stays/StaysPorts.cs` — `SplitCheckoutFolio` gains optional `PayerKind = "guest"` (last positional, defaulted: no caller breaks).
- `src/Hcc.Application/Billing/SplitCheckoutPort.cs` — passes the folio's `PayerKind`; `IssueFolioInvoicesAsync` iterates `SplitFolioRules.InInvoiceOrder` instead of `OrderBy(Seq)`.
- `src/Hcc.Contracts/Billing/SplitFolioContracts.cs`, `src/Hcc.Contracts/Stays/StaysContracts.cs` — doc comments only (no shape change).
Contract: `02 Planning/agents/SF-CONTRACT.md` — I7, §2.1 (`Booking.invoiceNo`), §5.2, §5.3, §5.7 golden (B = n, A = n+1), naming owner 2 Dec 2026, SFQ-15.
No migration (4947 not used), no SCHEMA bump, no new state field, no APK version change.

## 3. Tests
New:
- `03 Prototype/tests/stream-sf2a-invorder.mjs` — 8 tests: pure order + `sfStayInvoiceNo`; two folios (B n, A n+1, per-folio amounts, B2B/B2C docs, gap-free); three folios company + Udhaar + guest (C, B, A); four folios (C, D, A, B); ₹0 folio A (no invoice, fallback number); retry (same key = same state, second checkout refused and state untouched, gap-free); credit notes on A and on B target their own folio's invoice (approval target, `sfView`, GSTR-1 note `against`); single-folio unchanged.
- `03 Prototype/tests/sync-sf2a-invorder.mjs` — 2 tests: loader `Booking.invoiceNo` = A's even when the company holds the lowest number, A ₹0 → first in invoice order; INVOICE_ISSUE afterwards on company + Udhaar + guest = IssueInvoice C, B, A with per-folio keys, buyer B2B only for the company; nothing left → precheck refusal, no call.
- `08 Production/tests/Hcc.Billing.Tests/SplitInvoiceOrderTests.cs` — 5 unit tests (rank, 2 / 3 / 4 folios, single).
- `08 Production/tests/Hcc.Integration.Tests/SfInvoiceOrderTests.cs` — 2 HTTP end-to-end tests: (1) A guest + B Udhaar + C company: InvoiceNos = [C, B, A], seq consecutive, supply B2B/B2C/B2C; same Idempotency-Key replay returns the same numbers and 3 invoices only; new-key checkout → 409 INVALID_TRANSITION, still 3 invoices, MAX(seq) unchanged; credit-note request on folio A's invoice is stored against A's invoice_id; (2) A ₹0: no invoice for A, [C, B] consecutive, 2 invoices.

Existing tests that pinned the OLD order, changed minimally to the new order (owner 2 Dec 2026, SFQ-15):
- `03 Prototype/tests/stream-split-folio.mjs` — "[F8-SF-DOMAIN] checkout settles every folio …": title + `n(fa)=n(fb)+1` (was `n(fb)=n(fa)+1`).
- `03 Prototype/tests/stream-sf-golden.mjs` — "[SF-GOLDEN] two folios, two invoices …": title + the consecutive assertion reversed; message for `Booking.invoiceNo` now "folio A's number" (assertion unchanged).
- `03 Prototype/tests/stream-f8-int.mjs` — "[F8-INT] golden split stay …": title + the consecutive assertion reversed.
- `03 Prototype/tests/sync-f8c-split.mjs` — "[F8C-SYNC] CREDIT_NOTE … INVOICE_ISSUE …": expected IssueInvoice call order B then A (was A then B); title.
- `08 Production/tests/Hcc.Integration.Tests/F8IntSplitGoldenTests.cs` — InvoiceNos = [B, A], seq(A) = seq(B)+1; doc comments.
- `08 Production/tests/Hcc.Integration.Tests/SfGoldenTests.cs` — InvoiceNos = [B, A].
- `08 Production/tests/Hcc.Integration.Tests/F8dTestsBTests.cs` — InvoiceNos = [noB, noA]; summary comment.
Amounts in every golden are unchanged (A 1,850, B 9,450, Σ 11,300); `sf-golden.fixture.json` unchanged.

Runs (all through `Invoke-Serialized.ps1`, label `sf2a-invorder`):
- `npx tsc --noEmit` (light): exit 0.
- `npm test` with `HCC_TEST_ONLY=sf2a-invorder|split-folio|sf-golden|f8-int|f8c-split|f8e-r8|f8-fix|f8-tests2|f8d-low|rpt-docs|rpt-tax` (before the last two test fixes): 142/144 — the 2 failures were in my new file (a golden amount assumed ₹3,000 but room 105 is ₹2,000; `M.creditNoteDocument` is not exported by the mock bundle); both assertions rewritten; every existing split / tax / docs test passed in that run.
- `npm test` with `HCC_TEST_ONLY=sf2a-invorder` after the fixes: **66/66** (56 base tests + 10 new).
- `dotnet test tests/Hcc.Billing.Tests --filter SplitInvoiceOrderTests|SplitFolioTests`: **12/12**, build 0 errors.
- `dotnet test tests/Hcc.Integration.Tests --filter SfInvoiceOrderTests|SfGoldenTests|F8IntSplitGoldenTests|F8dTestsBTests|F8Tests2SplitTests|F8eR8CompanyCreditTests|F8dSplitMoneyTests|F8FixTests|F8cSyncWireTests`: **37/37**, 4 min 43 s, 0 warnings in the output.
- Full `npm test` (once, 238 s): **did not complete** — 2,595 PASS lines and **no FAIL line**, then the process ended with exit 1 and no summary line right after the last test of `stream-rpt-acc.mjs` (no error text in stdout/stderr; looks like the abrupt-exit / truncation seen before on this PC, not a test failure). To cover what it did not reach, without a second full run: `HCC_TEST_ONLY=^stream-rpt-built` **68/68**, and `HCC_TEST_ONLY=^(stream-rpt-[c-z]|stream-rq|stream-r[s-z]|stream-[s-z]|sync-)` (every remaining stream-* and all sync-* suites) **879/879**. So every suite passed in one of the three runs, but there is no single green full-run count for this branch; the gate should take it.

## 4. Consumers checked ("first invoice of a stay = the guest's")
Prototype:
- Tax documents (`domain/gstr1.ts`, `domain/reports/tax/*`: invoice register, GST by bill, documents issued, SAC summary, bill corrections): enumerate `sfInvoiceDocs` per folio; registers sort by number; credit notes `against` = the folio view's invoice → correct, unchanged.
- Folio / tax-invoice / credit-note prints (`domain/reports/documents/folio.ts`): `sfView(b, folio)` → own folio number → unchanged.
- Credit-note request (`handlers/folio.ts` CREDIT_NOTE, sync `money.ts` CREDIT_NOTE): target = that folio's invoice / IdDirectory key per folio → unchanged (tested).
- Collection detail, credit bills, company statement / company credit (`reports/money/*`, `p2-b/company-credit.ts`): per receipt folio invoice (F8-INT L1) → unchanged.
- Read `Booking.invoiceNo` as "the stay's bill number": guest register, refunds register, service lines, user-wise activity, Folios list search/column, folio modal heading, phone folio, `IssueInvoiceAction` visibility, bill correction (refused on split stays anyway). Kept correct by keeping `Booking.invoiceNo` = folio A's number (§1) — no change needed.
- `features/folio/Split.tsx`, `SplitLogic.ts`: per-folio `f.invoiceNo` → unchanged.
- Training fixtures (`06 Training`), history generator, scenarios: no split stays → unaffected.
Server:
- `DocumentSql` folio print, `GuestsSql.BillNoExpr`, `SqlMoneyReportSource`, `P2BSource`, `SqlCompanyCreditStore`, `SqlSplitFolioStore`: all join `ivc.invoice` by the folio's own `source_id` → unaffected by order.
- Credit notes (`ivc.credit_note_request.invoice_id`), bill correction (refused on split), Tally export (per invoice / voucher) → per invoice, unaffected.
- `CheckoutStayResult.InvoiceNos` order changes (now invoice order); its only client (`frontdesk.ts`) uses it for the SFQ-19 warning (empty / non-empty) → unaffected.
- Server never re-issues in bulk after check-out; "Issue invoice" afterwards is the client's per-folio `IssueInvoice`, now in the new order.

## 5. Not verified
- Full server suite not run (rule 6); only the split-folio test classes listed above.
- No browser / phone check of the screens (no UI change except the SFQ-19 warning text).
- Partial failure of "Issue invoice" afterwards in production (company invoice issued, then the guest's refused): `Booking.invoiceNo` then falls back to the company number, so the desktop `IssueInvoiceAction` and the phone "Issue invoice" item (both hidden when `Booking.invoiceNo` is set) disappear although folio A still needs a number. The same gap existed before this lane in letter order (A issued, B refused). Not changed here (UI scope, the phone file is FIT-watched); the sync precheck and send are per folio and correct, so a fix is only the button condition (`sfFoliosToInvoice(b).length`). Suggested follow-up.
- Pre-existing, not caused by this lane: the refunds register and service-lines report show the stay number (A's) for a refund / line of another folio.

## 6. Defaults used (rule 10)
1. **Udhaar before guest** (orchestrator default in the brief).
2. **Letter order among several guest-payer folios**, so a second guest-payer folio B comes after A (A guest, B guest, C company → C, A, B). The brief says "guest-payer folios in letter order (A last)"; both cannot hold when there is a second guest-payer folio; the explicit "letter order" rule was taken. "A last" holds whenever A is the only guest-payer folio (every case built today in tests and the golden).
3. **group** payer (not built, refused) ranks after Udhaar, before guest; an unknown kind ranks as guest.
4. **`Booking.invoiceNo` stays folio A's number** (else the first in invoice order), not "the lowest number", so stay-level screens and reports keep showing the guest's bill.

## 7. Open questions
- Default 2 above (second guest-payer folio before or after A?) — confirm with the owner.
- Decision Register DEC-279 ("allocated in letter order A, B, C, D … Booking.invoiceNo holds the first number") is now out of date; not edited (rule 9) — the orchestrator should record SFQ-15 there.
- `CLAUDE.md` F8 paragraph says "in letter order" — out of date; not edited (rule 9).

## 8. Shared files touched
None of the §2 shared files (no `Hcc.slnx`, migrations lock, report registry, `v22-fixes.css`, `navmap.ts`, FIT allow-list). No FIT-watched phone-layout file changed. Line endings kept (all touched files LF; `git diff --stat` = `--ignore-cr-at-eol`).
